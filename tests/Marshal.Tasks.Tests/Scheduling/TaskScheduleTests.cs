using Marshal.Abstractions.Tasks;
using Marshal.Data;
using Marshal.Data.Tasks;
using Marshal.Tasks.Scheduling;
using Marshal.Tasks.Store;
using Marshal.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using static Marshal.Testing.TestExecutionContext;

namespace Marshal.Tasks.Tests.Scheduling;

public sealed class TaskScheduleTests : IAsyncLifetime
{
    // 2026-03-25 10:00 UTC; Vienna switches to summer time on 29 March 2026 (02:00 -> 03:00).
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 3, 25, 10, 0, 0, TimeSpan.Zero));
    private TestDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _database = await TestDatabase.CreateAsync();
        _database.Accessor.Current = Text(OwnerA);
    }

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task Cron_DailyAcrossDaylightSavingChange_StaysAtLocalTime()
    {
        TaskRecord task = await CreateAsync(TaskTrigger.Cron("0 7 * * *"), "briefing");

        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 26), Utc(2026, 4, 2), Ct);

        Assert.False(result.Truncated);
        Assert.Equal(7, result.Runs.Count);
        Assert.All(result.Runs, run => Assert.Equal((task.Id, "briefing"), (run.TaskId, run.Name)));
        // 07:00 Vienna: UTC+1 until 28 March, UTC+2 from 29 March.
        Assert.Equal(
            ["2026-03-26T06:00:00Z", "2026-03-27T06:00:00Z", "2026-03-28T06:00:00Z", "2026-03-29T05:00:00Z", "2026-03-30T05:00:00Z", "2026-03-31T05:00:00Z", "2026-04-01T05:00:00Z"],
            result.Runs.Select(run => run.StartsAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task At_ListedOnlyInsideTheRange()
    {
        await CreateAsync(TaskTrigger.At(Utc(2026, 3, 27, 8)), "reminder");

        Assert.Single((await Schedule().ListAsync(Utc(2026, 3, 27), Utc(2026, 3, 28), Ct)).Runs);
        Assert.Empty((await Schedule().ListAsync(Utc(2026, 3, 28), Utc(2026, 3, 29), Ct)).Runs);
        // The end of the range is exclusive.
        Assert.Empty((await Schedule().ListAsync(Utc(2026, 3, 27), Utc(2026, 3, 27, 8), Ct)).Runs);
        Assert.Single((await Schedule().ListAsync(Utc(2026, 3, 27, 8), Utc(2026, 3, 28), Ct)).Runs);
    }

    [Fact]
    public async Task Cron_WithOneOccurrence_GivesOneRun()
    {
        await CreateAsync(TaskTrigger.Cron("0 9 15 6 *"), "yearly");

        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 25), Utc(2026, 6, 30), Ct);

        Assert.Single(result.Runs);
        Assert.Equal(Utc(2026, 6, 15, 7), result.Runs[0].StartsAt);
    }

    [Fact]
    public async Task EventDrivenNowAndAfterTasks_AreNotListed()
    {
        TaskRecord first = await CreateAsync(TaskTrigger.At(Utc(2026, 3, 27, 8)), "first");
        await CreateAsync(TaskTrigger.Event("""{"source":"ha"}"""), "on-event");
        await CreateAsync(TaskTrigger.Now(), "now");
        await CreateAsync(TaskTrigger.After(first.Id), "after");

        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 25), Utc(2026, 5, 1), Ct);

        Assert.Equal(["first"], result.Runs.Select(run => run.Name));
    }

    [Fact]
    public async Task SystemJobs_AreNotListed()
    {
        await CreateAsync(TaskTrigger.Cron("0 3 * * *"), "backup", kind: TaskKind.System, job: "backup");
        await CreateAsync(TaskTrigger.Cron("0 7 * * *"), "briefing");

        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 26), Utc(2026, 3, 27), Ct);

        Assert.Equal(["briefing"], result.Runs.Select(run => run.Name));
    }

    [Fact]
    public async Task FinishedTasks_AreNotListed()
    {
        TaskRecord done = await CreateAsync(TaskTrigger.At(Utc(2026, 3, 27, 8)), "done");
        TaskRecord cancelled = await CreateAsync(TaskTrigger.At(Utc(2026, 3, 27, 9)), "cancelled");
        TaskRecord live = await CreateAsync(TaskTrigger.At(Utc(2026, 3, 27, 10)), "live");
        await SetStatusAsync(done.Id, AgentTaskStatus.Done);
        await SetStatusAsync(cancelled.Id, AgentTaskStatus.Cancelled);

        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 25), Utc(2026, 4, 1), Ct);

        Assert.Equal([live.Id], result.Runs.Select(run => run.TaskId));
    }

    [Fact]
    public async Task PastRuns_AreNotListed_RangeStartsAtNow()
    {
        await CreateAsync(TaskTrigger.Cron("0 7,15 * * *"), "twice");

        // Now is 10:00 UTC (11:00 Vienna) on the 25th: 07:00 Vienna has passed, 15:00 Vienna has not.
        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 25), Utc(2026, 3, 26), Ct);

        Assert.Equal(Utc(2026, 3, 25, 14), result.Runs[0].StartsAt);
        Assert.DoesNotContain(result.Runs, run => run.StartsAt < _time.GetUtcNow());
    }

    [Fact]
    public async Task Runs_AreMergedByTime_AcrossTasks()
    {
        await CreateAsync(TaskTrigger.Cron("0 8 * * *"), "morning");
        await CreateAsync(TaskTrigger.Cron("0 7 * * *"), "early");
        await CreateAsync(TaskTrigger.At(Utc(2026, 3, 26, 6, 30)), "between");

        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 26), Utc(2026, 3, 27), Ct);

        Assert.Equal(["early", "between", "morning"], result.Runs.Select(run => run.Name));
    }

    [Fact]
    public async Task UnnamedTask_HasNullName_AndNoGoalIsReturned()
    {
        await CreateAsync(TaskTrigger.At(Utc(2026, 3, 27, 8)), name: null);

        ScheduledRun run = Assert.Single((await Schedule().ListAsync(Utc(2026, 3, 25), Utc(2026, 4, 1), Ct)).Runs);

        Assert.Null(run.Name);
        Assert.DoesNotContain("Goal", typeof(ScheduledRun).GetProperties().Select(property => property.Name));
    }

    [Fact]
    public async Task FrequentTask_IsCutOffAt500Runs_EarliestFirst()
    {
        await CreateAsync(TaskTrigger.Cron("*/5 * * * *"), "frequent");

        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 25), Utc(2026, 4, 25), Ct);

        Assert.Equal(500, result.Runs.Count);
        Assert.True(result.Truncated);
        Assert.Equal(Utc(2026, 3, 25, 10, 0), result.Runs[0].StartsAt);
        Assert.Equal(result.Runs.Select(run => run.StartsAt).Order(), result.Runs.Select(run => run.StartsAt));
    }

    [Fact]
    public async Task ExactlyTheLimit_IsNotTruncated()
    {
        await CreateAsync(TaskTrigger.Cron("*/5 * * * *"), "frequent");

        // 500 runs of five minutes after 10:00 UTC end at 51:40 hours later; ask for exactly that window.
        TaskScheduleResult result = await Schedule().ListAsync(Utc(2026, 3, 25), Utc(2026, 3, 25, 10, 0).AddMinutes(5 * 500), Ct);

        Assert.Equal(500, result.Runs.Count);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task OtherOwnersTasks_AreNotListed()
    {
        _database.Accessor.Current = Text(OwnerB);
        await CreateAsync(TaskTrigger.At(Utc(2026, 3, 27, 8)), "bobs");
        _database.Accessor.Current = Text(OwnerA);

        Assert.Empty((await Schedule().ListAsync(Utc(2026, 3, 25), Utc(2026, 4, 1), Ct)).Runs);
    }

    private static DateTimeOffset Utc(int year, int month, int day, int hour = 0, int minute = 0) => new(year, month, day, hour, minute, 0, TimeSpan.Zero);

    private TaskSchedule Schedule() => new(Store(), new ViennaProfiles(), _database.Accessor, _time);

    private EfTaskStore Store() => new(_database.Factory, _database.Accessor, new ViennaProfiles(), Options.Create(new TaskOptions()), _time);

    private async Task<TaskRecord> CreateAsync(TaskTrigger trigger, string? name, TaskKind kind = TaskKind.Agent, string? job = null) =>
        (await Store().CreateAsync(new NewTask { Goal = "secret goal text", Trigger = trigger, Name = name, Kind = kind, Job = job }, Ct)).Value;

    private async Task SetStatusAsync(TaskId id, AgentTaskStatus status)
    {
        await using MarshalDbContext db = _database.CreateContext(OwnerA);
        AgentTask row = await db.AgentTasks.SingleAsync(candidate => candidate.Id == id, Ct);
        row.Status = status;
        await db.SaveChangesAsync(Ct);
    }
}
