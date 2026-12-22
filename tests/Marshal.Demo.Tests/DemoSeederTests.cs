using Marshal.Abstractions;
using Marshal.Abstractions.Audit;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Memory;
using Marshal.Abstractions.Notifications;
using Marshal.Abstractions.Runs;
using Marshal.Abstractions.Tasks;
using Marshal.Data;
using Marshal.Data.Audit;
using Marshal.Data.Conversations;
using Marshal.Data.Demo;
using Marshal.Data.Identity;
using Marshal.Data.Maintenance;
using Marshal.Data.Memory;
using Marshal.Demo.Seeding;
using Marshal.Memory;
using Marshal.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Demo.Tests;

public sealed class DemoSeederTests : IAsyncLifetime
{
    private static readonly OwnerId Owner = TestExecutionContext.OwnerA;

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 13, 9, 30, 0, TimeSpan.Zero));
    private TestDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _database = await TestDatabase.CreateAsync();

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task Seed_WritesEveryPartForTheOwner()
    {
        int recorded = (await Seeder().SeedAsync(Owner, Ct)).Value;

        await using MarshalDbContext db = _database.CreateContext(Owner);
        List<Session> sessions = await db.Sessions.ToListAsync(Ct);
        List<Run> runs = await db.Runs.ToListAsync(Ct);
        Assert.Contains(sessions, session => session.Source == SessionSource.Web);
        Assert.Contains(runs, run => run.InputMode == InputMode.Voice && run.SatelliteId == "assist_satellite.kitchen");
        Assert.Contains(runs, run => run.InputMode == InputMode.Voice && run.SatelliteId == "assist_satellite.office");
        Assert.All(runs, run => Assert.True(db.RunSteps.Any(step => step.RunId == run.Id)));
        Assert.Contains(runs, run => run.TaskId is not null);
        Assert.Contains(await db.AgentTasks.ToListAsync(Ct), task => task.Name == "morning" && task.ResultBody is not null);
        Assert.Contains(await db.Notifications.ToListAsync(Ct), notification => notification.Outcome == NotificationOutcome.Inboxed);
        PendingAction approval = Assert.Single(await db.PendingActions.ToListAsync(Ct));
        Assert.Equal(("printer.cancel", Abstractions.Guard.PendingActionStatus.Pending), (approval.Tool, approval.Status));
        Assert.Equal(AgentTaskStatus.Waiting, (await db.AgentTasks.SingleAsync(task => task.Id == approval.TaskId, Ct)).Status);
        Assert.True(await db.Chunks.CountAsync(Ct) >= 4);
        Assert.True(await db.ChunkEdges.AnyAsync(Ct));
        Assert.Equal(recorded, await db.DemoSeeds.CountAsync(Ct));
    }

    [Fact]
    public async Task Seed_MemoryHasAClosedChunkAVersionWithValidTimeAndAnOpenProposal()
    {
        await Seeder().SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(Owner);
        DateTimeOffset now = _time.GetUtcNow();
        Assert.Contains(await db.Chunks.ToListAsync(Ct), chunk => chunk.ValidTo is { } end && end <= now);
        Assert.Contains(await db.ChunkVersions.ToListAsync(Ct), version => version.ValidTo is not null && version.ValidFrom < version.ValidTo);
        MemoryProposal proposal = Assert.Single(await db.MemoryProposals.ToListAsync(Ct));
        Assert.Equal((MemoryProposalKind.Duplicate, MemoryProposalStatus.Open), (proposal.Kind, proposal.Status));
        List<string> chunks = [.. (await db.Chunks.Select(row => row.Id).ToListAsync(Ct)).Select(id => id.ToString())];
        Assert.Contains(proposal.ChunkA.ToString(), chunks);
        Assert.Contains(proposal.ChunkB.ToString(), chunks);
        Assert.Equal([proposal.Id.ToString()], Recorded(await db.DemoSeeds.ToListAsync(Ct), "memory_proposals"));
    }

    [Fact]
    public async Task Seed_EmbeddingServerTimesOut_SeedsTheRestAndLaterTheMemories()
    {
        var failing = new TimingOutEmbeddings();
        Result<int> first = await Seeder(embeddings: failing).SeedAsync(Owner, Ct);

        Assert.True(first.IsSuccess);
        await using (MarshalDbContext db = _database.CreateContext(Owner))
        {
            Assert.False(await db.Chunks.AnyAsync(Ct));
            Assert.True(await db.Sessions.AnyAsync(Ct));
        }

        DemoSeeder later = Seeder();
        Assert.True(await later.NeedsMemoryAsync(Owner, Ct));
        Result<int> second = await later.SeedMemoryAsync(Owner, Ct);

        Assert.True(second.IsSuccess);
        Assert.False(await later.NeedsMemoryAsync(Owner, Ct));
        await using MarshalDbContext after = _database.CreateContext(Owner);
        Assert.True(await after.Chunks.CountAsync(Ct) >= 4);
        Assert.True(await after.ChunkEdges.AnyAsync(Ct));
        Assert.Single(await after.MemoryProposals.ToListAsync(Ct));
        Assert.Equal(second.Value, await after.DemoSeeds.CountAsync(row => row.Entity == "chunks" || row.Entity == "memory_proposals", Ct));
    }

    [Fact]
    public async Task Seed_MemorySeeded_NothingMoreToDo_AndAResetIsNotUndone()
    {
        DemoSeeder seeder = Seeder();
        await seeder.SeedAsync(Owner, Ct);

        Assert.False(await seeder.NeedsMemoryAsync(Owner, Ct));

        await using (MarshalDbContext db = _database.CreateContext(Owner))
        {
            db.DemoSeeds.RemoveRange(await db.DemoSeeds.ToListAsync(Ct));
            await db.SaveChangesAsync(Ct);
        }

        Assert.False(await seeder.NeedsMemoryAsync(Owner, Ct));
    }

    [Fact]
    public async Task SeedMemory_HostStopping_Propagates()
    {
        using var stopping = new CancellationTokenSource();
        await Seeder(embeddings: new TimingOutEmbeddings()).SeedAsync(Owner, Ct);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Seeder().SeedMemoryAsync(Owner, stopping.Token));
    }

    [Fact]
    public async Task Seed_EveryTopLevelRowIsRecorded()
    {
        await Seeder().SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(Owner);
        List<DemoSeed> seeds = await db.DemoSeeds.ToListAsync(Ct);
        Assert.Equal((await db.Sessions.Select(row => row.Id).ToListAsync(Ct)).Select(id => id.ToString()).Order(), Recorded(seeds, "sessions"));
        Assert.Equal((await db.Runs.Select(row => row.Id).ToListAsync(Ct)).Select(id => id.ToString()).Order(), Recorded(seeds, "runs"));
        Assert.Equal((await db.AgentTasks.Select(row => row.Id).ToListAsync(Ct)).Select(id => id.ToString()).Order(), Recorded(seeds, "agent_tasks"));
        Assert.Equal((await db.Notifications.Select(row => row.Id).ToListAsync(Ct)).Select(id => id.ToString()).Order(), Recorded(seeds, "notifications"));
        Assert.Equal((await db.PendingActions.Select(row => row.Id).ToListAsync(Ct)).Select(id => id.ToString()).Order(), Recorded(seeds, "pending_actions"));
        Assert.Equal((await db.Chunks.Select(row => row.Id).ToListAsync(Ct)).Select(id => id.ToString()).Order(), Recorded(seeds, "chunks"));
        Assert.All(seeds, seed => Assert.Equal(_time.GetUtcNow(), seed.SeededAt));
    }

    [Fact]
    public async Task Seed_TimesAreRelativeToTheSeedTime()
    {
        await Seeder().SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(Owner);
        DateTimeOffset now = _time.GetUtcNow();
        List<Run> runs = await db.Runs.ToListAsync(Ct);
        Assert.All(runs, run => Assert.InRange(run.StartedAt, now.AddDays(-3), now));
        Assert.Contains(runs, run => run.StartedAt < now.AddHours(-12));
        Assert.All(await db.Notifications.ToListAsync(Ct), notification => Assert.InRange(notification.CreatedAt, now.AddDays(-3), now));
        Assert.True((await db.PendingActions.SingleAsync(Ct)).ExpiresAt > now.AddDays(1));
    }

    [Fact]
    public async Task Seed_OtherOwnersSeeNothing()
    {
        await Seeder().SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(TestExecutionContext.OwnerB);
        Assert.Empty(await db.Sessions.ToListAsync(Ct));
        Assert.Empty(await db.Runs.ToListAsync(Ct));
        Assert.Empty(await db.DemoSeeds.ToListAsync(Ct));
    }

    [Fact]
    public async Task Seed_AlreadySeeded_Refused()
    {
        DemoSeeder seeder = Seeder();
        await seeder.SeedAsync(Owner, Ct);

        Result<int> again = await seeder.SeedAsync(Owner, Ct);

        Assert.Equal("demo.already_seeded", again.Error.Code);
        Assert.True(await seeder.IsSeededAsync(Owner, Ct));
    }

    [Fact]
    public async Task Seed_WithAllParts_BackgroundResultAndReasoningSeeded()
    {
        await Seeder().SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(Owner);
        Assert.Contains(await db.AgentTasks.ToListAsync(Ct), task => task.OriginSessionId is not null && task.ResultBody is not null);
        Assert.Contains(await db.RunSteps.Where(step => step.Kind == RunStepKind.ModelCall).ToListAsync(Ct), step => step.Payload!.Contains("\"reasoning\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Seed_WithoutBackgroundResultsAndReasoning_PartsSkipped()
    {
        await Seeder(new DemoSeedParts(BackgroundResults: false, Reasoning: false)).SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(Owner);
        Assert.DoesNotContain(await db.AgentTasks.ToListAsync(Ct), task => task.OriginSessionId is not null);
        Assert.DoesNotContain(await db.RunSteps.ToListAsync(Ct), step => step.Payload != null && step.Payload.Contains("\"reasoning\"", StringComparison.Ordinal));
        Assert.True(await db.Runs.AnyAsync(Ct));
    }

    [Fact]
    public async Task Seed_WithTheMaintenanceItem_TheDemoNozzleIsDueSoon()
    {
        await Seeder(DemoSeedParts.All with { MaintenanceItem = true }).SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(Owner);
        MaintenanceState state = Assert.Single(await db.MaintenanceStates.ToListAsync(Ct));
        Assert.Equal((DemoMaintenance.ItemId, DemoMaintenance.SeededUsage, "h"), (state.ItemId, state.LastValue - state.Baseline, state.Unit));
        Assert.Equal(DemoPrinter.TotalPrintHours(_time.GetUtcNow()), state.LastValue);
        Assert.Contains(await db.DemoSeeds.ToListAsync(Ct), seed => seed.Entity == "maintenance_state" && seed.RowId == DemoMaintenance.ItemId);
    }

    [Fact]
    public async Task Seed_WithoutTheMaintenanceItem_NoState()
    {
        await Seeder().SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(Owner);
        Assert.False(await db.MaintenanceStates.AnyAsync(Ct));
    }

    [Fact]
    public async Task Seed_AuditsAsSystem()
    {
        await Seeder().SeedAsync(Owner, Ct);

        await using MarshalDbContext db = _database.CreateContext(Owner);
        AuditEvent audit = Assert.Single(await db.AuditEvents.ToListAsync(Ct));
        Assert.Equal(("demo.seed", AuditActorKind.System), (audit.Action, audit.ActorKind));
    }

    private static IEnumerable<string> Recorded(List<DemoSeed> seeds, string entity) =>
        seeds.Where(seed => seed.Entity == entity).Select(seed => seed.RowId).Order();

    private DemoSeeder Seeder(DemoSeedParts? parts = null, Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>? embeddings = null) => new(
        _database.Factory,
        _database.Accessor,
        new SqliteMemoryStore(_database.Factory, embeddings ?? new FakeEmbeddingGenerator(), _database.Accessor, _time),
        new EfUserProfileProvider(_database.Factory),
        new DbAuditLog(_database.Factory, _database.Accessor, _time),
        Options.Create(new RecordingOptions()),
        _time,
        parts ?? DemoSeedParts.All);

    /// <summary>An embedding server that does not answer: its HTTP client gives up with a timeout, not a cancellation.</summary>
    private sealed class TimingOutEmbeddings : Microsoft.Extensions.AI.IEmbeddingGenerator<string, Microsoft.Extensions.AI.Embedding<float>>
    {
        public Task<Microsoft.Extensions.AI.GeneratedEmbeddings<Microsoft.Extensions.AI.Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, Microsoft.Extensions.AI.EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
