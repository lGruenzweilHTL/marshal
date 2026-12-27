using Marshal.Abstractions.Audit;
using Marshal.Abstractions.Tasks;
using Marshal.Data.Identity;
using Marshal.Tasks.KillSwitch;
using Marshal.Tasks.Store;
using Marshal.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using static Marshal.Testing.TestExecutionContext;

namespace Marshal.Tasks.Tests.KillSwitch;

public sealed class EfKillSwitchTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 9, 29, 10, 0, 0, TimeSpan.Zero));
    private readonly FakeAuditLog _audit = new();
    private readonly RecordingScheduler _scheduler = new();
    private TestDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync();
        _database.Accessor.Current = Text(OwnerA);
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task Activate_CancelsUnfinishedAgentTasksStopsRunsAndAudits()
    {
        TaskRecord pending = await CreateAsync(TaskKind.Agent, TaskTrigger.Now());
        TaskRecord running = await SetStatusAsync(await CreateAsync(TaskKind.Agent), AgentTaskStatus.Running);
        TaskRecord done = await SetStatusAsync(await CreateAsync(TaskKind.Agent), AgentTaskStatus.Done);
        TaskRecord backup = await CreateAsync(TaskKind.System);
        _database.Accessor.Current = Text(OwnerB);
        TaskRecord foreign = await CreateAsync(TaskKind.Agent);
        _database.Accessor.Current = Text(OwnerA) with { RunId = Marshal.Abstractions.Runs.RunId.New() };

        int cancelled = await Switch().ActivateAsync(Ct);

        Assert.Equal(2, cancelled);
        Assert.Equal(AgentTaskStatus.Cancelled, await StatusAsync(pending.Id));
        Assert.Equal(AgentTaskStatus.Cancelled, await StatusAsync(running.Id));
        Assert.Equal(AgentTaskStatus.Done, await StatusAsync(done.Id));
        Assert.Equal(AgentTaskStatus.Pending, await StatusAsync(backup.Id));
        Assert.Equal(new HashSet<TaskId> { pending.Id, running.Id }, _scheduler.Cancelled.ToHashSet());
        Assert.True(await Switch().IsActiveAsync(Ct));
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal(("tasks.stop_all", AuditActorKind.User, _database.Accessor.Current!.RunId), (entry.Action, entry.ActorKind, entry.RunId));

        _database.Accessor.Current = Text(OwnerB);
        Assert.False(await Switch().IsActiveAsync(Ct));
        Assert.Equal(AgentTaskStatus.Pending, await StatusAsync(foreign.Id));
    }

    [Fact]
    public async Task Activate_RecurringAndFutureTasksKeepTheirTrigger_ReleaseLeavesThemWaiting()
    {
        TaskRecord daily = await SetStatusAsync(await CreateAsync(TaskKind.Agent, TaskTrigger.Cron("0 6 * * *")), AgentTaskStatus.Waiting);
        TaskRecord runningDaily = await CreateAsync(TaskKind.Agent, TaskTrigger.Cron("0 7 * * *"));
        runningDaily = (await Store().UpdateAsync(runningDaily with { Status = AgentTaskStatus.Running, NextRunAt = null }, Ct)).Value;
        TaskRecord runningWatch = await CreateAsync(TaskKind.Agent, TaskTrigger.Event("""{"source":"ha"}"""));
        runningWatch = (await Store().UpdateAsync(runningWatch with { Status = AgentTaskStatus.Running, TriggerPayload = "{}" }, Ct)).Value;
        TaskRecord watch = await CreateAsync(TaskKind.Agent, TaskTrigger.Event("""{"source":"ha"}""", once: true));
        TaskRecord later = await CreateAsync(TaskKind.Agent);
        TaskRecord follower = await CreateAsync(TaskKind.Agent, TaskTrigger.After(later.Id));
        TaskRecord approval = await CreateAsync(TaskKind.Agent, TaskTrigger.Now());
        approval = (await Store().UpdateAsync(approval with { Status = AgentTaskStatus.Waiting, NextRunAt = null }, Ct)).Value;

        int cancelled = await Switch().ActivateAsync(Ct);
        await Switch().ReleaseAsync(Ct);

        Assert.Equal(2, cancelled);
        await AssertTaskAsync(daily, AgentTaskStatus.Waiting, daily.NextRunAt);
        await AssertTaskAsync(runningDaily, AgentTaskStatus.Waiting, new DateTimeOffset(2026, 9, 30, 5, 0, 0, TimeSpan.Zero));
        await AssertTaskAsync(runningWatch, AgentTaskStatus.Waiting, null);
        await AssertTaskAsync(watch, AgentTaskStatus.Pending, null);
        await AssertTaskAsync(later, AgentTaskStatus.Pending, later.NextRunAt);
        await AssertTaskAsync(follower, AgentTaskStatus.Pending, null);
        await AssertTaskAsync(approval, AgentTaskStatus.Waiting, null);
        Assert.Contains(runningDaily.Id, _scheduler.Cancelled);
        Assert.Contains(runningWatch.Id, _scheduler.Cancelled);
    }

    [Fact]
    public async Task Release_EndsThePauseAndAudits()
    {
        await Switch().ActivateAsync(Ct);

        await Switch().ReleaseAsync(Ct);

        Assert.False(await Switch().IsActiveAsync(Ct));
        Assert.Equal(["tasks.stop_all", "tasks.resume"], _audit.Entries.Select(entry => entry.Action));
        Assert.True(_scheduler.Woken > 0);
    }

    private EfKillSwitch Switch() => new(_database.Factory, Store(), new EfUserPreferencesStore(_database.Factory, new FixedInstanceTimeZone()), _scheduler, _audit, _database.Accessor, new ViennaProfiles(), _time);

    private EfTaskStore Store() => new(_database.Factory, _database.Accessor, new ViennaProfiles(), Options.Create(new TaskOptions()), _time);

    private async Task AssertTaskAsync(TaskRecord task, AgentTaskStatus status, DateTimeOffset? nextRunAt)
    {
        TaskRecord now = (await Store().GetAsync(task.Id, Ct)).Value;
        Assert.Equal((task.Trigger, status, nextRunAt), (now.Trigger, now.Status, now.NextRunAt));
    }

    private async Task<TaskRecord> CreateAsync(TaskKind kind, TaskTrigger? trigger = null) =>
        (await Store().CreateAsync(new NewTask { Goal = "Do it.", Trigger = trigger ?? TaskTrigger.At(_time.GetUtcNow().AddHours(1)), Kind = kind, Job = kind == TaskKind.System ? "backup" : null }, Ct)).Value;

    private async Task<TaskRecord> SetStatusAsync(TaskRecord task, AgentTaskStatus status) =>
        (await Store().UpdateAsync(task with { Status = status }, Ct)).Value;

    private async Task<AgentTaskStatus> StatusAsync(TaskId id)
    {
        await using Marshal.Data.MarshalDbContext db = _database.CreateContext();
        return Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.IgnoreQueryFilters(db.AgentTasks).Single(task => task.Id == id).Status;
    }

    private sealed class RecordingScheduler : ITaskScheduler
    {
        public List<TaskId> Cancelled { get; } = [];

        public int Woken { get; private set; }

        public void Wake() => Woken++;

        public void CancelRun(TaskId task) => Cancelled.Add(task);
    }
}
