using Marshal.Abstractions;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.InputRequests;
using Marshal.Abstractions.Notifications;
using Marshal.Abstractions.Runs;
using Marshal.Abstractions.Suggestions;
using Marshal.Abstractions.Tasks;
using Marshal.Abstractions.Tools;
using Marshal.Api.Stats;
using Marshal.Tasks.Suggestions;
using Marshal.Testing;
using Microsoft.Extensions.Time.Testing;
using static Marshal.Testing.TestExecutionContext;

namespace Marshal.Api.Tests.Stats;

public sealed class StatsReaderTests
{
    // 2026-06-01 00:30 in Vienna (still 31 May in UTC).
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 5, 31, 22, 30, 0, TimeSpan.Zero));
    private Fakes _fakes = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cost_ComesFromTheRunQueriesInTheUsersTimeZone()
    {
        _fakes.Runs.Cost = new CostReport("Europe/Vienna", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1),
            [new DailyCost(new DateOnly(2026, 6, 1), 0.42m, new Dictionary<string, decimal>(), 0)], 0.42m, new Dictionary<string, decimal>(), 0);
        _fakes.Runs.TodayStats = new RunStats(12, 1, null);
        _fakes.Runs.LastDayStats = new RunStats(40, 2, 820);

        StatsResponse response = await Reader().ReadAsync(StatsSections.Cost, Ct);

        Assert.Equal(new CostStats(0.42m, 0.42m, 12, 1, 820), response.Cost);
        Assert.Equal(new DateOnly(2026, 6, 1), _fakes.Runs.CostFrom);
        // Today in Vienna starts at 31 May 22:00 UTC.
        Assert.Equal(new DateTimeOffset(2026, 5, 31, 22, 0, 0, TimeSpan.Zero), _fakes.Runs.StatsRanges[0].From);
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 22, 0, 0, TimeSpan.Zero), _fakes.Runs.StatsRanges[0].To);
        Assert.Null(response.Attention);
        Assert.Null(response.Tasks);
    }

    [Fact]
    public async Task Cost_NoRuns_IsZeroWithoutMedian()
    {
        _fakes.Runs.Cost = new CostReport("Europe/Vienna", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 1), [], 0m, new Dictionary<string, decimal>(), 0);

        CostStats cost = (await Reader().ReadAsync(StatsSections.Cost, Ct)).Cost!;

        Assert.Equal(new CostStats(0m, 0m, 0, 0, null), cost);
    }

    [Fact]
    public async Task Attention_CountsTheQueuesAndTheInbox()
    {
        _fakes.Approvals.Pending = [Approval(), Approval()];
        _fakes.InputRequests.Pending = [InputRequest()];
        _fakes.Suggestions.Open = 2;
        _fakes.Inbox.Count = 3;

        AttentionStats attention = (await Reader().ReadAsync(StatsSections.Attention, Ct)).Attention!;

        Assert.Equal(new AttentionStats(2, 1, 2, 3), attention);
    }

    [Fact]
    public async Task Tasks_CountsAgentTasksOnly_AndSummarizesHealth()
    {
        DateTimeOffset now = _time.GetUtcNow();
        _fakes.Tasks.Records =
        [
            AgentTask(AgentTaskStatus.Running),
            AgentTask(AgentTaskStatus.Waiting, nextRun: now.AddHours(5)),
            AgentTask(AgentTaskStatus.Pending, nextRun: now.AddHours(2)),
            AgentTask(AgentTaskStatus.Failed, updatedAt: now.AddHours(-1)),
            AgentTask(AgentTaskStatus.Failed, updatedAt: now.AddHours(-30)),
            AgentTask(AgentTaskStatus.Running, kind: TaskKind.System),
            AgentTask(AgentTaskStatus.Pending, nextRun: now.AddMinutes(10), kind: TaskKind.System),
        ];
        _fakes.KillSwitch.Active = true;
        _fakes.Health.Warnings =
        [
            new HealthWarning("mcp:x", "mcp.unreachable", HealthSeverity.Warning, new HealthText("geheim", "secret host name"), null, now),
            new HealthWarning("database", "db.down", HealthSeverity.Error, new HealthText("de", "en"), null, now),
        ];

        TaskStats stats = (await Reader().ReadAsync(StatsSections.Tasks, Ct)).Tasks!;

        Assert.Equal((1, 1, 1, now.AddHours(2), true, 2, HealthSeverity.Error), (stats.Running, stats.Waiting, stats.FailedLastDay, stats.NextRunAt, stats.KillSwitchActive, stats.HealthWarnings, stats.HealthSeverity));
        Assert.False(string.IsNullOrEmpty(stats.Version));
    }

    [Fact]
    public async Task Tasks_Healthy_HasNoSeverityAndNoNextRun()
    {
        TaskStats stats = (await Reader().ReadAsync(StatsSections.Tasks, Ct)).Tasks!;

        Assert.Equal((0, 0, 0, (DateTimeOffset?)null, false, 0, (HealthSeverity?)null), (stats.Running, stats.Waiting, stats.FailedLastDay, stats.NextRunAt, stats.KillSwitchActive, stats.HealthWarnings, stats.HealthSeverity));
    }

    [Fact]
    public async Task SectionsNotRequested_AreNotRead()
    {
        await Reader().ReadAsync(StatsSections.Attention, Ct);
        Assert.Equal(0, _fakes.Runs.Calls + _fakes.Tasks.Calls + _fakes.KillSwitch.Calls + _fakes.Health.Calls);

        _fakes = new Fakes();
        await Reader().ReadAsync(StatsSections.Cost, Ct);
        Assert.Equal(0, _fakes.Approvals.Calls + _fakes.InputRequests.Calls + _fakes.Suggestions.Calls + _fakes.Inbox.Calls + _fakes.Tasks.Calls);

        _fakes = new Fakes();
        await Reader().ReadAsync(StatsSections.Tasks, Ct);
        Assert.Equal(0, _fakes.Approvals.Calls + _fakes.InputRequests.Calls + _fakes.Suggestions.Calls + _fakes.Inbox.Calls);

        StatsResponse none = await Reader().ReadAsync(StatsSections.None, Ct);
        Assert.Equal(new StatsResponse(null, null, null), none);
    }

    private StatsReader Reader() => new(
        _fakes.Runs, _fakes.Approvals, _fakes.InputRequests, _fakes.Suggestions, _fakes.Inbox, _fakes.Tasks, _fakes.KillSwitch, _fakes.Health,
        new FakeUserPreferencesStore(), new FakeExecutionContextAccessor(Text(OwnerA)), _time);

    private static PendingActionRecord Approval() => new()
    {
        Id = PendingActionId.New(),
        OwnerId = OwnerA,
        Tool = new ToolId("ha", "unlock_door"),
        ArgumentsJson = """{"door":"front"}""",
        Summary = "Unlock the front door",
        Reasons = [],
        Nonce = "n",
        Language = "en",
        CreatedAt = DateTimeOffset.UnixEpoch,
        ExpiresAt = DateTimeOffset.UnixEpoch,
    };

    private static InputRequestRecord InputRequest() => new()
    {
        Id = InputRequestId.New(),
        OwnerId = OwnerA,
        ServerId = "paperless",
        Tool = new ToolId("paperless", "file"),
        ArgumentsJson = "{}",
        Mode = InputRequestMode.Form,
        Message = "Which folder?",
        Nonce = "n",
        Language = "en",
        CreatedAt = DateTimeOffset.UnixEpoch,
        ExpiresAt = DateTimeOffset.UnixEpoch,
    };

    private TaskRecord AgentTask(AgentTaskStatus status, DateTimeOffset? nextRun = null, DateTimeOffset? updatedAt = null, TaskKind kind = TaskKind.Agent) => new()
    {
        Id = TaskId.New(),
        OwnerId = OwnerA,
        CreatedBy = TaskCreator.User,
        Kind = kind,
        Goal = "a confidential goal",
        Trigger = TaskTrigger.Now(),
        Status = status,
        NextRunAt = nextRun,
        Budget = new TaskBudget(),
        Spent = TaskSpend.Zero,
        Deliveries = [],
        Depth = 0,
        CreatedAt = _time.GetUtcNow(),
        UpdatedAt = updatedAt ?? _time.GetUtcNow(),
        RowVersion = 1,
    };

    private sealed class Fakes
    {
        public FakeRuns Runs { get; } = new();

        public FakeApprovals Approvals { get; } = new();

        public FakeInputRequests InputRequests { get; } = new();

        public FakeSuggestions Suggestions { get; } = new();

        public FakeInbox Inbox { get; } = new();

        public FakeTasks Tasks { get; } = new();

        public FakeKillSwitch KillSwitch { get; } = new();

        public FakeHealth Health { get; } = new();
    }

    private sealed class FakeRuns : IRunQueries
    {
        public int Calls { get; private set; }

        public CostReport Cost { get; set; } = new("Europe/Vienna", default, default, [], 0m, new Dictionary<string, decimal>(), 0);

        public DateOnly? CostFrom { get; private set; }

        public RunStats TodayStats { get; set; } = new(0, 0, null);

        public RunStats LastDayStats { get; set; } = new(0, 0, null);

        public List<(DateTimeOffset From, DateTimeOffset To)> StatsRanges { get; } = [];

        public Task<CostReport> CostAsync(DateOnly from, DateOnly to, TimeZoneInfo timeZone, CancellationToken cancellationToken)
        {
            Calls++;
            CostFrom = from;
            return Task.FromResult(Cost);
        }

        public Task<RunStats> StatsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
        {
            Calls++;
            StatsRanges.Add((from, to));
            return Task.FromResult(StatsRanges.Count == 1 ? TodayStats : LastDayStats);
        }

        public Task<IReadOnlyList<RunSummary>> ListAsync(RunFilter filter, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<RunDetail?> GetAsync(RunId id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeApprovals : IApprovalQueue
    {
        public int Calls { get; private set; }

        public IReadOnlyList<PendingActionRecord> Pending { get; set; } = [];

        public Task<IReadOnlyList<PendingActionRecord>> ListPendingAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Pending);
        }

        public Task<PendingActionRecord> EnqueueAsync(FreezeRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<PendingActionRecord>> DecideAsync(PendingActionId id, bool approve, DecidedBy decidedBy, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeInputRequests : IInputRequestQueue
    {
        public int Calls { get; private set; }

        public IReadOnlyList<InputRequestRecord> Pending { get; set; } = [];

        public Task<IReadOnlyList<InputRequestRecord>> ListPendingAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Pending);
        }

        public Task<InputRequestRecord> CreateAsync(NewInputRequest request, MarshalExecutionContext context, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<InputRequestRecord?> GetAsync(InputRequestId id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<InputRequestRecord>> AnswerAsync(InputRequestId id, System.Text.Json.JsonElement? content, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<InputRequestRecord>> DeclineAsync(InputRequestId id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeSuggestions : ISuggestionStore
    {
        public int Calls { get; private set; }

        public int Open { get; set; }

        public Task<int> CountOpenAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Open);
        }

        public Task<SuggestionDetectorStats> GetStatsAsync(string detector, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SuggestionDetectorStats>> ListStatsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> SentSinceAsync(string detector, string dedupeKey, DateTimeOffset since, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task AddAsync(SuggestionRecord suggestion, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetNotificationAsync(Guid id, Guid notificationId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SuggestionRecord?> GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<SuggestionRecord>> ListOpenAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<SuggestionRecord>> DecideAsync(Guid id, SuggestionStatus status, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MuteAsync(string detector, DateTimeOffset? until, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task ResetAsync(string detector, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<(Guid Id, OwnerId Owner)?> FindByNonceAsync(string nonce, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<(Guid Id, OwnerId Owner, string Detector, string DedupeKey, DateTimeOffset ExpiresAt)>> ListAllOpenAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeInbox : INotificationInbox
    {
        public int Calls { get; private set; }

        public int Count { get; set; }

        public Task<int> CountAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Count);
        }

        public Task<IReadOnlyList<InboxItem>> ListAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> ConsumeAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeTasks : ITaskStore
    {
        public int Calls { get; private set; }

        public IReadOnlyList<TaskRecord> Records { get; set; } = [];

        public Task<IReadOnlyList<TaskRecord>> ListAsync(TaskFilter filter, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<TaskRecord>>([.. Records.Where(task => filter.Statuses is null || filter.Statuses.Contains(task.Status))]);
        }

        public Task<Result<TaskRecord>> CreateAsync(NewTask task, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<TaskRecord>> GetAsync(TaskId id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<TaskRecord>> FindAsync(string reference, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<TaskRecord>> UpdateAsync(TaskRecord task, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<TaskRecord>> SetToolPolicyAsync(TaskId id, IReadOnlyList<string> policy, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<OwnedTask>> GetDueAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<OwnedTask>> GetDuePreparationsAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DateTimeOffset?> GetNextRunAtAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<TaskWatch>> GetWatchesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<OwnedTask>> GetPendingDeliveriesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<OwnedTask>> GetRunningAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeKillSwitch : IKillSwitch
    {
        public int Calls { get; private set; }

        public bool Active { get; set; }

        public Task<bool> IsActiveAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Active);
        }

        public Task<int> ActivateAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task ReleaseAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeHealth : ISystemHealth
    {
        private int _calls;

        public int Calls => _calls;

        public IReadOnlyList<HealthWarning> Warnings { get; set; } = [];

        public IReadOnlyList<HealthWarning> Last
        {
            get
            {
                _calls++;
                return Warnings;
            }
        }

        public Task<IReadOnlyList<HealthWarning>> GetWarningsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
