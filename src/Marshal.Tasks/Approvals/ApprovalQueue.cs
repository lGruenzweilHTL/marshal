#pragma warning disable CA1711 // "Queue" is the domain term (the review queue), not a collection type.

using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.InputRequests;
using Marshal.Abstractions.Notifications;
using Marshal.Abstractions.Tasks;
using Marshal.Abstractions.Tools;
using Marshal.Core.Guard;
using Marshal.Data;
using Marshal.Tasks.Running;
using Marshal.Tasks.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marshal.Tasks.Approvals;

/// <summary>
/// <see cref="IApprovalQueue"/>: a background run's confirm-tier call is frozen for <see cref="TaskOptions.ApprovalTtl"/>
/// and sent to the owner as an actionable push (reasons verbatim). A decision from the review queue or a
/// nonce-verified push action executes exactly the frozen action as the task's owner and resumes the waiting task
/// with a payload saying what was decided and what came of it. Expiry counts as rejection. An approval of a run
/// without a task (an AI task) has nothing to resume: approving executes the frozen action and sends the owner a
/// <c>low</c> notification with the result. Once a decision is stored, executing and resuming run for the application,
/// not for the request that decided; <see cref="ResumeInterruptedAsync"/> resumes what a stop or crash cut off.
/// </summary>
public sealed partial class ApprovalQueue(
    IPendingActionStore store,
    ITaskStore tasks,
    INotificationSender notifications,
    IToolRegistry registry,
    IRiskEngine riskEngine,
    IExecutionContextAccessor executionContext,
    IDbContextFactory<MarshalDbContext> contexts,
    ITaskScheduler scheduler,
    IOptions<TaskOptions> options,
    IHostApplicationLifetime lifetime,
    TimeProvider time,
    ILogger<ApprovalQueue> logger) : IApprovalQueue
{
    /// <summary>Prefix of the push action that approves (followed by the nonce).</summary>
    public const string ApprovePrefix = "MARSHAL_APPROVE_";

    /// <summary>Prefix of the push action that rejects (followed by the nonce).</summary>
    public const string RejectPrefix = "MARSHAL_REJECT_";

    /// <summary>Top-level key of the trigger payload a decision resumes a task with.</summary>
    public const string PayloadKey = "approval";

    /// <summary>Key of the payload's taint kind, present when the executed action returned untrusted content.</summary>
    public const string TaintKey = "taint";

    /// <summary>Notification source of approvals that belong to no task.</summary>
    public const string TasklessSource = "approval";

    private const int MaxResultLength = 300;

    private const string FailedText = "The action failed with an unexpected error. It may have been carried out partly.";

    /// <summary>Payload text of a decided action whose execution nobody saw end.</summary>
    internal const string UnknownResultText = "Marshal stopped before the result was recorded, so whether the action ran is unknown. It was not repeated.";

    // Decisions being carried out right now, which the start-up pass must leave alone.
    private readonly ConcurrentDictionary<PendingActionId, byte> _deciding = new();

    public async Task<PendingActionRecord> EnqueueAsync(FreezeRequest request, CancellationToken cancellationToken)
    {
        PendingActionRecord frozen = await store.FreezeAsync(request with { ExpiresAt = time.GetUtcNow() + options.Value.ApprovalTtl, Queued = true }, cancellationToken);
        bool german = frozen.Language == "de";
        Result<Guid> sent = await notifications.SendAsync(new NotificationRequest
        {
            Owner = frozen.OwnerId,
            Source = frozen.TaskId is { } task ? $"task:{task}" : TasklessSource,
            Priority = NotificationPriority.Normal,
            Channel = DeliveryChannel.Push,
            Text = $"{frozen.Summary}. {string.Join(" ", frozen.Reasons.Select(reason => reason.Sentence))}",
            TaskId = frozen.TaskId,
            PendingActionId = frozen.Id,
            Link = $"review/{frozen.Id}",
            Tag = $"approval-{frozen.Id}",
            Actions =
            [
                new NotificationAction(ApprovePrefix + frozen.Nonce, german ? "Freigeben" : "Approve"),
                new NotificationAction(RejectPrefix + frozen.Nonce, german ? "Ablehnen" : "Reject"),
            ],
        }, cancellationToken);
        if (sent.IsFailure)
            LogNotifyFailed(frozen.Id, sent.Error.Message);
        return frozen;
    }

    public Task<IReadOnlyList<PendingActionRecord>> ListPendingAsync(CancellationToken cancellationToken) =>
        store.ListQueuedAsync(cancellationToken);

    public async Task<Result<PendingActionRecord>> DecideAsync(PendingActionId id, bool approve, DecidedBy decidedBy, CancellationToken cancellationToken)
    {
        PendingActionRecord? action = await store.GetAsync(id, cancellationToken);
        if (action is not { Queued: true })
            return ApprovalErrors.NotFound();
        if (action.Status != PendingActionStatus.Pending)
            return ApprovalErrors.AlreadyDecided();
        if (action.TaskId is not { } taskId)
            return await DecideTasklessAsync(action, approve, decidedBy);

        Result<TaskRecord> task = await tasks.GetAsync(taskId, cancellationToken);
        if (task.IsSuccess && task.Value.Status == AgentTaskStatus.Running)
            return ApprovalErrors.TaskBusy();
        if (task.IsFailure || task.Value.Status != AgentTaskStatus.Waiting)
        {
            await store.DecideAsync(id, PendingActionStatus.Dropped, DecidedBy.System, cancellationToken);
            return ApprovalErrors.TaskEnded();
        }

        if (time.GetUtcNow() >= action.ExpiresAt)
        {
            await ExpireAsync(action);
            return ApprovalErrors.Expired();
        }

        // From here on the client may leave: what is decided gets done.
        CancellationToken stopping = lifetime.ApplicationStopping;
        _deciding[id] = 0;
        try
        {
            Result decided = await store.DecideAsync(id, approve ? PendingActionStatus.Approved : PendingActionStatus.Rejected, decidedBy, stopping);
            if (decided.IsFailure)
                return decided.Error.Type == ErrorType.Conflict ? ApprovalErrors.AlreadyDecided() : ApprovalErrors.NotFound();

            (JsonObject payload, string? taint) = approve
                ? await ExecuteAsync(action, task.Value, stopping)
                : (Payload(action, "rejected"), null);
            await ResumeAsync(id, taskId, payload, taint, stopping);
        }
        finally
        {
            _deciding.TryRemove(id, out _);
        }

        LogDecided(id, approve ? "approved" : "rejected", decidedBy);
        return action with { Status = approve ? PendingActionStatus.Approved : PendingActionStatus.Rejected };
    }

    /// <summary>
    /// Handles a <c>mobile_app_notification_action</c> identifier. Only an approve / reject action with the nonce of a
    /// pending background approval is accepted, decided as that approval's owner; anything else is logged and ignored.
    /// </summary>
    /// <returns>True when a decision was made.</returns>
    public async Task<bool> HandlePushActionAsync(string action, CancellationToken cancellationToken)
    {
        bool approve = action.StartsWith(ApprovePrefix, StringComparison.Ordinal);
        if (!approve && !action.StartsWith(RejectPrefix, StringComparison.Ordinal))
            return false;
        string nonce = action[(approve ? ApprovePrefix : RejectPrefix).Length..];

        Owned? owned = null;
        if (nonce.Length > 0)
        {
            await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
            owned = await db.PendingActions.IgnoreQueryFilters().AsNoTracking()
                .Where(row => row.Nonce == nonce && row.Queued)
                .Select(row => new Owned(row.Id, row.OwnerId))
                .SingleOrDefaultAsync(cancellationToken);
        }

        if (owned is null)
        {
            LogUnknownNonce();
            return false;
        }

        using (executionContext.Use(BackgroundTaskScheduler.SystemContext(owned.OwnerId)))
        {
            Result<PendingActionRecord> decided = await DecideAsync(owned.Id, approve, DecidedBy.Push, cancellationToken);
            if (decided.IsFailure)
                LogPushRefused(owned.Id, decided.Error.Code);
            return decided.IsSuccess;
        }
    }

    /// <summary>Expires the overdue background approvals of every owner and resumes their tasks with a rejection.</summary>
    public async Task ExpireDueAsync(CancellationToken cancellationToken)
    {
        List<Owned> overdue;
        await using (MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken))
        {
            DateTimeOffset now = time.GetUtcNow();
            overdue = await db.PendingActions.IgnoreQueryFilters().AsNoTracking()
                .Where(row => row.Queued && row.Status == PendingActionStatus.Pending && row.ExpiresAt <= now)
                .Select(row => new Owned(row.Id, row.OwnerId))
                .ToListAsync(cancellationToken);
        }

        foreach (Owned approval in overdue)
        {
            using (executionContext.Use(BackgroundTaskScheduler.SystemContext(approval.OwnerId)))
            {
                PendingActionRecord? action = await store.GetAsync(approval.Id, cancellationToken);
                if (action is null)
                    continue;

                if (action.TaskId is not { } taskId)
                {
                    await ExpireAsync(action);
                    continue;
                }

                // The asking run is still finishing; the next pass expires it.
                Result<TaskRecord> task = await tasks.GetAsync(taskId, cancellationToken);
                if (task.IsSuccess && task.Value.Status == AgentTaskStatus.Running)
                    continue;

                await ExpireAsync(action);
            }
        }
    }

    private async Task ExpireAsync(PendingActionRecord action)
    {
        CancellationToken stopping = lifetime.ApplicationStopping;
        Result expired = await store.DecideAsync(action.Id, PendingActionStatus.Expired, DecidedBy.System, stopping);
        if (expired.IsFailure)
            return;

        LogDecided(action.Id, "expired", DecidedBy.System);
        if (action.TaskId is not { } taskId)
            return;

        JsonObject payload = Payload(action, "rejected");
        payload["reason"] = "expired";
        await ResumeAsync(action.Id, taskId, payload, null, stopping);
    }

    // No task waits: rejection ends it; approval executes the frozen action and tells the owner what came of it.
    private async Task<Result<PendingActionRecord>> DecideTasklessAsync(PendingActionRecord action, bool approve, DecidedBy decidedBy)
    {
        if (time.GetUtcNow() >= action.ExpiresAt)
        {
            await ExpireAsync(action);
            return ApprovalErrors.Expired();
        }

        CancellationToken cancellationToken = lifetime.ApplicationStopping;
        Result decided = await store.DecideAsync(action.Id, approve ? PendingActionStatus.Approved : PendingActionStatus.Rejected, decidedBy, cancellationToken);
        if (decided.IsFailure)
            return decided.Error.Type == ErrorType.Conflict ? ApprovalErrors.AlreadyDecided() : ApprovalErrors.NotFound();

        LogDecided(action.Id, approve ? "approved" : "rejected", decidedBy);
        if (!approve)
            return action with { Status = PendingActionStatus.Rejected };

        var context = new MarshalExecutionContext
        {
            OwnerId = action.OwnerId,
            Source = SessionSource.Task,
            InputMode = InputMode.Text,
            Language = action.Language,
            SatelliteId = action.SatelliteId,
            IsInteractive = false,
            RunId = action.RunId,
        };

        Result<ToolOutput> result;
        try
        {
            using (executionContext.Use(context))
                (_, result) = await FrozenActions.ExecuteAsync(registry, riskEngine, action, context, cancellationToken);
        }
        catch (Exception exception) when (!IsShutdown(exception))
        {
            LogExecutionFailed(action.Id, exception);
            result = new Error("approval.execution_failed", FailedText);
        }

        Result<Guid> sent = await notifications.SendAsync(new NotificationRequest
        {
            Owner = action.OwnerId,
            Source = TasklessSource,
            Priority = NotificationPriority.Low,
            Text = ResultText(action, result),
            PendingActionId = action.Id,
            Link = $"review/{action.Id}",
        }, cancellationToken);
        if (sent.IsFailure)
            LogNotifyFailed(action.Id, sent.Error.Message);
        return action with { Status = PendingActionStatus.Approved };
    }

    private static string ResultText(PendingActionRecord action, Result<ToolOutput> result)
    {
        bool german = action.Language == "de";
        if (result.IsFailure)
            return german ? $"Freigegeben: {action.Summary}. Das ist fehlgeschlagen: {result.Error.Message}" : $"Approved: {action.Summary}. It failed: {result.Error.Message}";

        string content = result.Value.Content.Length > MaxResultLength ? result.Value.Content[..MaxResultLength] + "…" : result.Value.Content;
        return german ? $"Freigegeben: {action.Summary}. Ergebnis: {content}" : $"Approved: {action.Summary}. Result: {content}";
    }

    // Exactly the frozen tool and arguments, as the task's owner in a background context. Untrusted output (an error text too) taints the
    // resumed run with the tool's taint kind.
    private async Task<(JsonObject Payload, string? Taint)> ExecuteAsync(PendingActionRecord action, TaskRecord task, CancellationToken cancellationToken)
    {
        var context = new MarshalExecutionContext
        {
            OwnerId = action.OwnerId,
            Source = SessionSource.Task,
            InputMode = InputMode.Text,
            Language = action.Language,
            SatelliteId = action.SatelliteId ?? task.OriginSatelliteId,
            IsInteractive = false,
            Template = task.Template ?? "default",
            TaskId = task.Id,
            ProjectId = task.ProjectId,
            RunId = action.RunId,
            ToolPolicy = task.ToolPolicy,
        };

        RegisteredTool? tool = registry.Current.FindById(action.Tool);
        JsonObject payload;
        try
        {
            Result<ToolOutput> result;
            using (executionContext.Use(context))
                (tool, result) = await FrozenActions.ExecuteAsync(registry, riskEngine, action, context, cancellationToken);

            payload = Payload(action, "approved");
            if (result.IsFailure)
                payload["error"] = result.Error.Message;
            else
                payload["result"] = result.Value.Content;
        }
        catch (Exception exception) when (!IsShutdown(exception))
        {
            LogExecutionFailed(action.Id, exception);
            payload = Payload(action, "failed");
            payload["error"] = FailedText;
        }

        return (payload, tool is { Descriptor.UntrustedOutput: true } ? tool.Descriptor.TaintKind ?? tool.Id.Namespace : null);
    }

    // A cancellation because Marshal stops is left to the start-up pass; anything else is the action's failure.
    private bool IsShutdown(Exception exception) =>
        exception is OperationCanceledException && lifetime.ApplicationStopping.IsCancellationRequested;

    private static JsonObject Payload(PendingActionRecord action, string decision) => new()
    {
        ["id"] = action.Id.ToString(),
        ["tool"] = action.Tool.ToString(),
        ["summary"] = action.Summary,
        ["decision"] = decision,
    };

    private async Task ResumeAsync(PendingActionId id, TaskId taskId, JsonObject approval, string? taint, CancellationToken cancellationToken)
    {
        var payload = new JsonObject { [PayloadKey] = approval };
        if (taint is not null)
            payload[TaintKey] = taint;

        if (!await TaskResume.ResumeAsync(tasks, scheduler, time, taskId, payload.ToJsonString(), cancellationToken))
            LogResumeFailed(taskId);
        await ClearResumePendingAsync(id, cancellationToken);
    }

    /// <summary>
    /// The start-up pass: resumes the tasks whose decided action never resumed them, saying the result is unknown. The
    /// action is never repeated.
    /// </summary>
    public async Task ResumeInterruptedAsync(CancellationToken cancellationToken)
    {
        List<Owned> interrupted;
        await using (MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken))
        {
            interrupted = await db.PendingActions.IgnoreQueryFilters().AsNoTracking()
                .Where(row => row.ResumePending)
                .Select(row => new Owned(row.Id, row.OwnerId))
                .ToListAsync(cancellationToken);
        }

        foreach (Owned approval in interrupted.Where(approval => !_deciding.ContainsKey(approval.Id)))
        {
            using (executionContext.Use(BackgroundTaskScheduler.SystemContext(approval.OwnerId)))
            {
                PendingActionRecord? action = await store.GetAsync(approval.Id, cancellationToken);
                if (action?.TaskId is not { } taskId || !await StillWaitsAsync(taskId, cancellationToken))
                {
                    await ClearResumePendingAsync(approval.Id, cancellationToken);
                    continue;
                }

                JsonObject payload = Payload(action, action.Status == PendingActionStatus.Approved ? "approved" : "rejected");
                if (action.Status == PendingActionStatus.Approved)
                    payload["error"] = UnknownResultText;
                await ResumeAsync(action.Id, taskId, payload, null, cancellationToken);
            }
        }
    }

    // Waiting with nothing to run on, and no other question open that would resume it.
    private async Task<bool> StillWaitsAsync(TaskId taskId, CancellationToken cancellationToken)
    {
        Result<TaskRecord> task = await tasks.GetAsync(taskId, cancellationToken);
        if (task is not { IsSuccess: true, Value: { Status: AgentTaskStatus.Waiting, NextRunAt: null, TriggerPayload: null } })
            return false;

        await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
        return !await db.PendingActions.AnyAsync(row => row.TaskId == taskId && row.Queued && row.Status == PendingActionStatus.Pending, cancellationToken)
            && !await db.PendingInputRequests.AnyAsync(row => row.TaskId == taskId && row.Status == InputRequestStatus.Pending, cancellationToken);
    }

    private async Task ClearResumePendingAsync(PendingActionId id, CancellationToken cancellationToken)
    {
        await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.PendingActions.Where(row => row.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(row => row.ResumePending, false), cancellationToken);
    }

    private sealed record Owned(PendingActionId Id, OwnerId OwnerId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Approval {PendingActionId} was queued, but its push failed: {Reason}")]
    private partial void LogNotifyFailed(PendingActionId pendingActionId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Approval {PendingActionId}: {Decision} by {DecidedBy}")]
    private partial void LogDecided(PendingActionId pendingActionId, string decision, DecidedBy decidedBy);

    [LoggerMessage(Level = LogLevel.Error, Message = "Executing approval {PendingActionId} failed")]
    private partial void LogExecutionFailed(PendingActionId pendingActionId, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Push approval action with an unknown nonce ignored")]
    private partial void LogUnknownNonce();

    [LoggerMessage(Level = LogLevel.Information, Message = "Push decision for approval {PendingActionId} refused: {Code}")]
    private partial void LogPushRefused(PendingActionId pendingActionId, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Task {TaskId} was not resumed with its approval decision (it no longer waits or could not be saved)")]
    private partial void LogResumeFailed(TaskId taskId);
}
