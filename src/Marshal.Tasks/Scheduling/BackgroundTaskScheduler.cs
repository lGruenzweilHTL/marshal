using System.Collections.Concurrent;
using System.Threading.Channels;
using Marshal.Abstractions;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Notifications;
using Marshal.Abstractions.Tasks;
using Marshal.Core.Agent;
using Marshal.Tasks.Deliveries;
using Marshal.Tasks.KillSwitch;
using Marshal.Tasks.Limits;
using Marshal.Tasks.Running;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marshal.Tasks.Scheduling;

/// <summary>
/// Runs due tasks. One loop sleeps until the earliest <c>next_run_at</c> (or a <see cref="TaskSignals.Wake"/>), then queues the
/// due tasks in run-time order; <see cref="TaskOptions.Workers"/> workers claim each task by moving it to
/// <c>running</c> with its row version, so a task is never run twice, run it as its owner and apply the outcome.
/// Tasks left <c>running</c> by a crash become <c>pending</c> again at startup. Preparation runs become due at
/// <c>next_prepare_at</c>; a worker claims one by clearing that time, runs it without changing the task's status and
/// stores its result as the prepared notes. A failed preparation leaves the main run as it was. A failed run of a
/// recurring task keeps the schedule; the owner is told about the first failure after a success.
/// </summary>
internal sealed partial class BackgroundTaskScheduler(
    ITaskStore store,
    TaskSignals signals,
    IEnumerable<ITaskRunner> runners,
    IDeliveryDispatcher deliveries,
    INotificationSender notifications,
    TaskBudgets budgets,
    TaskPauses pauses,
    IExecutionContextAccessor executionContext,
    IUserProfileProvider profiles,
    IOptions<TaskOptions> options,
    TimeProvider time,
    ILogger<BackgroundTaskScheduler> logger) : BackgroundService
{
    private const int DueBatch = 100;
    private const int ApplyAttempts = 5;
    private const int MaxNameInNotification = 60;
    private const string RestartNote = "The previous run was interrupted by a restart and did not finish.";

    // Even without a wake, the loop re-reads the store this often (guards against missed signals and clock jumps).
    private static readonly TimeSpan _maxSleep = TimeSpan.FromMinutes(1);

    private readonly Dictionary<TaskKind, ITaskRunner> _runners = runners.ToDictionary(runner => runner.Kind);
    private readonly Channel<WorkItem> _queue = Channel.CreateBounded<WorkItem>(new BoundedChannelOptions(DueBatch) { SingleReader = false, SingleWriter = true });
    private readonly ConcurrentDictionary<WorkItem, byte> _queued = new();
    private volatile bool _sleeping;
    private int _busy;
    private int _idleWorkers;

    /// <summary>True while the loop sleeps and no worker is claiming or finishing a task (for tests).</summary>
    internal bool IsIdle =>
        _sleeping && Volatile.Read(ref _busy) == 0 && (_queue.Reader.Count == 0 || Volatile.Read(ref _idleWorkers) == 0);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RecoverInterruptedAsync(stoppingToken);
        Task[] workers = [.. Enumerable.Range(0, Math.Max(1, options.Value.Workers)).Select(_ => Task.Run(() => WorkAsync(stoppingToken), stoppingToken))];
        try
        {
            await LoopAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }

        _queue.Writer.TryComplete();
        try
        {
            await Task.WhenAll(workers);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task LoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            DateTimeOffset now = time.GetUtcNow();
            TimeSpan sleep = _maxSleep;
            try
            {
                foreach (OwnedTask due in await store.GetDueAsync(now, DueBatch, stoppingToken))
                {
                    if (_queued.TryAdd(new WorkItem(due, Prepare: false), 0))
                        await _queue.Writer.WriteAsync(new WorkItem(due, Prepare: false), stoppingToken);
                }

                foreach (OwnedTask due in await store.GetDuePreparationsAsync(now, DueBatch, stoppingToken))
                {
                    if (_queued.TryAdd(new WorkItem(due, Prepare: true), 0))
                        await _queue.Writer.WriteAsync(new WorkItem(due, Prepare: true), stoppingToken);
                }

                // When the earliest task is already due it is queued; the workers wake the loop when they finish.
                DateTimeOffset? next = await store.GetNextRunAtAsync(stoppingToken);
                if (next > now && next - now < sleep)
                    sleep = next.Value - now;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                LogLoopFailed(exception);
            }

            await SleepAsync(sleep, stoppingToken);
        }
    }

    private async Task SleepAsync(TimeSpan duration, CancellationToken stoppingToken)
    {
        using var sleeping = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var timer = Task.Delay(duration, time, sleeping.Token);
        Task signal = signals.WaitAsync(sleeping.Token);
        _sleeping = true;
        try
        {
            await Task.WhenAny(timer, signal);
        }
        finally
        {
            _sleeping = false;
            await sleeping.CancelAsync();
        }

        stoppingToken.ThrowIfCancellationRequested();
    }

    private async Task WorkAsync(CancellationToken stoppingToken)
    {
        while (true)
        {
            Interlocked.Increment(ref _idleWorkers);
            bool more;
            try
            {
                more = await _queue.Reader.WaitToReadAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                Interlocked.Decrement(ref _idleWorkers);
            }

            if (!more)
                return;
            if (!_queue.Reader.TryRead(out WorkItem? item))
                continue;

            OwnedTask due = item.Task;
            Interlocked.Increment(ref _busy);
            try
            {
                using (executionContext.Use(SystemContext(due.OwnerId)))
                {
                    if (item.Prepare)
                        await PrepareAsync(due.Id, stoppingToken);
                    else
                        await ProcessAsync(due.Id, stoppingToken);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                LogProcessFailed(due.Id, exception);
            }
            finally
            {
                _queued.TryRemove(item, out _);
                Interlocked.Decrement(ref _busy);
                signals.Wake();
            }
        }
    }

    private async Task ProcessAsync(TaskId id, CancellationToken stoppingToken)
    {
        Result<TaskRecord> loaded = await store.GetAsync(id, stoppingToken);
        if (loaded.IsFailure)
            return;
        TaskRecord task = loaded.Value;
        if (task.Status is not (AgentTaskStatus.Pending or AgentTaskStatus.Waiting) || task.NextRunAt is null || task.NextRunAt > time.GetUtcNow())
            return;

        // Agent tasks that become due while the kill switch is active wait until it is released.
        if (task.Kind == TaskKind.Agent && await pauses.IsPausedAsync(task.OwnerId, stoppingToken))
        {
            await store.UpdateAsync(task with { StatusReason = EfKillSwitch.PausedReason, NextRunAt = null }, stoppingToken);
            return;
        }

        // System tasks run code without a model: no budget, no daily cap.
        Result<RunLimits> allowance = task.Kind == TaskKind.System ? new RunLimits() : await budgets.AllowanceAsync(task, stoppingToken);
        if (allowance.IsFailure)
        {
            await RefuseAsync(task, allowance.Error, stoppingToken);
            return;
        }

        Result<TaskRecord> claimed = await store.UpdateAsync(task with { Status = AgentTaskStatus.Running, StatusReason = null, NextRunAt = null }, stoppingToken);
        if (claimed.IsFailure)
            return; // Someone else claimed or changed it first.

        long started = time.GetTimestamp();
        TaskRunOutcome outcome = await RunAsync(claimed.Value, allowance.Value, stoppingToken);
        TaskSpend spend = outcome.Spend with { WallTime = time.GetElapsedTime(started), Runs = 1 };
        TaskRecord? finished = await ApplyAsync(id, outcome, spend, stoppingToken);
        await budgets.DrawDownAsync(claimed.Value, spend, stoppingToken);
        if (finished is not null && outcome.End == TaskRunEnd.Failed)
            await NotifyFailureAsync(task, finished, stoppingToken);
        if (finished is not null && outcome.End == TaskRunEnd.Done)
            await DispatchAsync(id, stoppingToken);
        if (finished is { Status: AgentTaskStatus.Done or AgentTaskStatus.Waiting } && outcome.End == TaskRunEnd.Done)
            await ReleaseDependentsAsync(id, stoppingToken);
    }

    private async Task PrepareAsync(TaskId id, CancellationToken stoppingToken)
    {
        Result<TaskRecord> loaded = await store.GetAsync(id, stoppingToken);
        if (loaded.IsFailure)
            return;
        TaskRecord task = loaded.Value;
        if (task.Status is not (AgentTaskStatus.Pending or AgentTaskStatus.Waiting) || task.NextPrepareAt is null || task.NextPrepareAt > time.GetUtcNow())
            return;

        // Without a preparer, while paused or over budget, the preparation is skipped; the main run goes ahead as usual.
        Result<RunLimits> allowance;
        if (!_runners.TryGetValue(task.Kind, out ITaskRunner? runner) || runner is not ITaskPreparer || task.Preparation is null)
            allowance = new Error("tasks.no_preparer", "No preparer is registered for this kind of task.", ErrorType.Unavailable);
        else if (await pauses.IsPausedAsync(task.OwnerId, stoppingToken))
            allowance = new Error("tasks.paused", "The owner's tasks are paused.", ErrorType.Unavailable);
        else
            allowance = await budgets.AllowanceAsync(task, stoppingToken);
        Result<TaskRecord> claimed = await store.UpdateAsync(task with { NextPrepareAt = null }, stoppingToken);
        if (claimed.IsFailure)
        {
            LogPreparationNotClaimed(id, claimed.Error.Code);
            return;
        }

        if (allowance.IsFailure)
        {
            LogPreparationSkipped(id, allowance.Error.Code);
            return;
        }

        long started = time.GetTimestamp();
        TaskPreparationOutcome outcome = await PrepareRunAsync((ITaskPreparer)runner!, claimed.Value, allowance.Value, stoppingToken);
        TaskSpend spend = outcome.Spend with { WallTime = time.GetElapsedTime(started) };
        if (outcome.Body is null)
            LogPreparationFailed(id, outcome.Reason ?? "error");

        for (int attempt = 0; attempt < ApplyAttempts; attempt++)
        {
            Result<TaskRecord> current = await store.GetAsync(id, stoppingToken);
            if (current.IsFailure || current.Value.Status is not (AgentTaskStatus.Pending or AgentTaskStatus.Waiting))
                break;

            PreparedNotes? notes = outcome.Body is { } body ? new PreparedNotes(body, outcome.Taint, time.GetUtcNow()) : null;
            if ((await store.UpdateAsync(current.Value with { Prepared = notes, Spent = current.Value.Spent.Add(spend) }, stoppingToken)).IsSuccess)
                break;
        }

        await budgets.DrawDownAsync(claimed.Value, spend, stoppingToken);
    }

    private async Task<TaskPreparationOutcome> PrepareRunAsync(ITaskPreparer preparer, TaskRecord task, RunLimits limits, CancellationToken stoppingToken)
    {
        using var run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        signals.RunStarted(task.Id, run);
        Interlocked.Decrement(ref _busy);
        try
        {
            return await preparer.PrepareAsync(task, limits, run.Token);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            return new TaskPreparationOutcome(null, [], TaskSpend.Zero, "cancelled");
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            LogRunFailed(task.Id, exception);
            return new TaskPreparationOutcome(null, [], TaskSpend.Zero, "error");
        }
        finally
        {
            signals.RunEnded(task.Id, run);
            Interlocked.Increment(ref _busy);
        }
    }

    private async Task DispatchAsync(TaskId id, CancellationToken stoppingToken)
    {
        try
        {
            await deliveries.DispatchAsync(id, stoppingToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            LogDispatchFailed(id, exception);
        }
    }

    // Over budget: the task fails. Daily cap reached: the task waits for the owner's next day.
    private async Task RefuseAsync(TaskRecord task, Error refusal, CancellationToken stoppingToken)
    {
        bool daily = refusal == TaskErrors.DailyCap();
        TaskRecord refused = daily
            ? task with { StatusReason = "daily_cap", NextRunAt = await budgets.NextDayAsync(task.OwnerId, stoppingToken) }
            : await FailedAsync(task with { TriggerPayload = null, Prepared = null }, "budget_exceeded", time.GetUtcNow(), stoppingToken);
        Result<TaskRecord> saved = await store.UpdateAsync(refused, stoppingToken);
        LogRefused(task.Id, refused.StatusReason!);
        if (!daily && saved.IsSuccess)
            await NotifyFailureAsync(task, saved.Value, stoppingToken);
    }

    private async Task<TaskRunOutcome> RunAsync(TaskRecord task, RunLimits limits, CancellationToken stoppingToken)
    {
        if (!_runners.TryGetValue(task.Kind, out ITaskRunner? runner))
            return TaskRunOutcome.Failed("no_runner");

        using var run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        signals.RunStarted(task.Id, run);
        Interlocked.Decrement(ref _busy);
        try
        {
            return await runner.RunAsync(task, limits, run.Token);
        }
        catch (OperationCanceledException) when (run.IsCancellationRequested && !stoppingToken.IsCancellationRequested)
        {
            return TaskRunOutcome.Failed("cancelled");
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            LogRunFailed(task.Id, exception);
            return TaskRunOutcome.Failed("error");
        }
        finally
        {
            signals.RunEnded(task.Id, run);
            Interlocked.Increment(ref _busy);
        }
    }

    // Tools may have changed the task during the run (notes, its own cancel), so the outcome is applied to a fresh copy.
    private async Task<TaskRecord?> ApplyAsync(TaskId id, TaskRunOutcome outcome, TaskSpend spend, CancellationToken stoppingToken)
    {
        for (int attempt = 0; attempt < ApplyAttempts; attempt++)
        {
            Result<TaskRecord> current = await store.GetAsync(id, stoppingToken);
            if (current.IsFailure || current.Value.Status != AgentTaskStatus.Running)
                return null; // Cancelled (or otherwise ended) while running: keep that.

            TaskRecord task = current.Value;
            DateTimeOffset now = time.GetUtcNow();
            // Prepared notes serve one main run.
            TaskRecord updated = task with
            {
                TriggerPayload = null,
                Notes = outcome.Notes ?? task.Notes,
                Spent = task.Spent.Add(spend),
                Prepared = null,
            };
            updated = outcome.End switch
            {
                TaskRunEnd.Done => await RearmAsync(updated with { Result = outcome.Result, ResultAt = now, Failing = false }, now, stoppingToken),
                TaskRunEnd.Waiting => updated with { Status = AgentTaskStatus.Waiting, NextRunAt = outcome.WakeAt },
                _ => await FailedAsync(updated, outcome.Reason, now, stoppingToken),
            };

            Result<TaskRecord> saved = await store.UpdateAsync(updated, stoppingToken);
            if (saved.IsSuccess)
                return saved.Value;
        }

        LogApplyGaveUp(id);
        return null;
    }

    // Recurring triggers wait for their next occurrence; one-shot triggers and once-watches are done.
    private async Task<TaskRecord> RearmAsync(TaskRecord task, DateTimeOffset now, CancellationToken cancellationToken) =>
        TaskTriggers.Recurs(task.Trigger)
            ? TaskTriggers.NextActivation(task, now, await profiles.TimeZoneAsync(task.OwnerId, cancellationToken))
            : task with { Status = AgentTaskStatus.Done, NextRunAt = null };

    // A failure keeps the schedule of a recurring task, with the reason shown until the next run.
    private async Task<TaskRecord> FailedAsync(TaskRecord task, string? reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        TaskRecord failed = task with { StatusReason = reason, Failing = true };
        return TaskTriggers.Recurs(task.Trigger)
            ? await RearmAsync(failed, now, cancellationToken)
            : failed with { Status = AgentTaskStatus.Failed, NextRunAt = null };
    }

    // Only the first failure after a success is news; one-time tasks end failed, which the owner sees as before.
    private async Task NotifyFailureAsync(TaskRecord before, TaskRecord after, CancellationToken cancellationToken)
    {
        if (before.Failing || !TaskTriggers.Recurs(after.Trigger))
            return;

        try
        {
            Result<UserProfile> profile = await profiles.GetAsync(after.OwnerId, cancellationToken);
            string name = after.Name ?? (after.Goal.Length <= MaxNameInNotification ? after.Goal : after.Goal[..MaxNameInNotification] + "…");
            Result<Guid> sent = await notifications.SendAsync(new NotificationRequest
            {
                Owner = after.OwnerId,
                Source = $"task:{after.Id}",
                Priority = NotificationPriority.Normal,
                Text = profile is { IsSuccess: true, Value.Language: "de" }
                    ? $"Die wiederkehrende Aufgabe „{name}“ ist fehlgeschlagen. Sie läuft beim nächsten Termin wieder."
                    : $"The recurring task “{name}” failed. It runs again at its next occurrence.",
                TaskId = after.Id,
                Link = $"tasks/{after.Id}",
                Tag = $"task-failed-{after.Id}",
            }, cancellationToken);
            if (sent.IsFailure)
                LogFailureNotNotified(after.Id, sent.Error.Message);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogFailureNotNotified(after.Id, exception.Message);
        }
    }

    private async Task ReleaseDependentsAsync(TaskId finished, CancellationToken stoppingToken)
    {
        var after = TaskTrigger.After(finished);
        IReadOnlyList<TaskRecord> waiting = await store.ListAsync(new TaskFilter([AgentTaskStatus.Pending, AgentTaskStatus.Waiting]), stoppingToken);
        foreach (TaskRecord dependent in waiting.Where(task => task.Trigger == after && task.NextRunAt is null))
            await store.UpdateAsync(dependent with { NextRunAt = time.GetUtcNow() }, stoppingToken);
    }

    private async Task RecoverInterruptedAsync(CancellationToken stoppingToken)
    {
        foreach (OwnedTask interrupted in await store.GetRunningAsync(stoppingToken))
        {
            using (executionContext.Use(SystemContext(interrupted.OwnerId)))
            {
                Result<TaskRecord> task = await store.GetAsync(interrupted.Id, stoppingToken);
                if (task.IsFailure)
                    continue;

                string notes = string.IsNullOrEmpty(task.Value.Notes) ? RestartNote : $"{task.Value.Notes}\n{RestartNote}";
                await store.UpdateAsync(task.Value with { Status = AgentTaskStatus.Pending, StatusReason = "restarted", NextRunAt = time.GetUtcNow(), Notes = notes }, stoppingToken);
                LogRecovered(interrupted.Id);
            }
        }
    }

    /// <summary>A queued main run or preparation run of a task.</summary>
    private sealed record WorkItem(OwnedTask Task, bool Prepare);

    /// <summary>The context background work runs in for <paramref name="owner"/>.</summary>
    internal static MarshalExecutionContext SystemContext(OwnerId owner) =>
        new() { OwnerId = owner, Source = SessionSource.Task, IsInteractive = false };

    [LoggerMessage(Level = LogLevel.Information, Message = "Preparation of task {TaskId} not started, the task could not be updated: {Code}")]
    private partial void LogPreparationNotClaimed(TaskId taskId, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Preparation of task {TaskId} skipped: {Code}")]
    private partial void LogPreparationSkipped(TaskId taskId, string code);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Preparation of task {TaskId} failed: {Reason}; the main run goes ahead without notes")]
    private partial void LogPreparationFailed(TaskId taskId, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Task scheduler loop failed")]
    private partial void LogLoopFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Processing task {TaskId} failed")]
    private partial void LogProcessFailed(TaskId taskId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Delivering the result of task {TaskId} failed")]
    private partial void LogDispatchFailed(TaskId taskId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Run of task {TaskId} failed")]
    private partial void LogRunFailed(TaskId taskId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outcome of task {TaskId} could not be saved after repeated conflicts")]
    private partial void LogApplyGaveUp(TaskId taskId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Task {TaskId} failed, but notifying its owner failed: {Reason}")]
    private partial void LogFailureNotNotified(TaskId taskId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Task {TaskId} not started: {Reason}")]
    private partial void LogRefused(TaskId taskId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Task {TaskId} was running at startup; it is pending again")]
    private partial void LogRecovered(TaskId taskId);
}
