using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.InputRequests;
using Marshal.Abstractions.Notifications;
using Marshal.Abstractions.Runs;
using Marshal.Abstractions.Tasks;
using Marshal.Api.Health;
using Marshal.Tasks.Suggestions;

namespace Marshal.Api.Stats;

/// <summary>
/// <see cref="IStatsReader"/> v1: runs, the review queues, the inbox, tasks, the kill switch and the last health result.
/// Everything is owner-scoped through the interfaces it reads; the result types hold no content.
/// </summary>
internal sealed class StatsReader(
    IRunQueries runs,
    IApprovalQueue approvals,
    IInputRequestQueue inputRequests,
    ISuggestionStore suggestions,
    INotificationInbox inbox,
    ITaskStore tasks,
    IKillSwitch killSwitch,
    ISystemHealth health,
    IUserPreferencesStore preferences,
    IExecutionContextAccessor executionContext,
    TimeProvider timeProvider) : IStatsReader
{
    private static readonly AgentTaskStatus[] _relevant = [AgentTaskStatus.Pending, AgentTaskStatus.Running, AgentTaskStatus.Waiting, AgentTaskStatus.Failed];

    public async Task<StatsResponse> ReadAsync(StatsSections sections, CancellationToken cancellationToken) => new(
        sections.HasFlag(StatsSections.Cost) ? await CostAsync(cancellationToken) : null,
        sections.HasFlag(StatsSections.Attention) ? await AttentionAsync(cancellationToken) : null,
        sections.HasFlag(StatsSections.Tasks) ? await TasksAsync(cancellationToken) : null);

    private async Task<CostStats> CostAsync(CancellationToken cancellationToken)
    {
        OwnerId owner = executionContext.Current?.OwnerId ?? throw new InvalidOperationException("Stats are read without an execution context.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById((await preferences.GetAsync(owner, cancellationToken)).TimeZone);
        DateTimeOffset now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);

        CostReport month = await runs.CostAsync(new DateOnly(today.Year, today.Month, 1), today, zone, cancellationToken);
        decimal costToday = month.Days.Where(day => day.Date == today).Sum(day => day.Total);
        RunStats todayRuns = await runs.StatsAsync(LocalMidnight(today, zone), LocalMidnight(today.AddDays(1), zone), cancellationToken);
        RunStats lastDay = await runs.StatsAsync(now.AddHours(-24), now.AddTicks(1), cancellationToken);
        return new CostStats(costToday, month.Total, todayRuns.Count, todayRuns.Failed, lastDay.MedianTimeToFirstDeltaMs);
    }

    private async Task<AttentionStats> AttentionAsync(CancellationToken cancellationToken) => new(
        (await approvals.ListPendingAsync(cancellationToken)).Count,
        (await inputRequests.ListPendingAsync(cancellationToken)).Count,
        await suggestions.CountOpenAsync(cancellationToken),
        await inbox.CountAsync(cancellationToken));

    private async Task<TaskStats> TasksAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset since = now.AddHours(-24);
        // System jobs are not tasks to the user; only agent tasks are counted.
        List<TaskRecord> agentTasks = [.. (await tasks.ListAsync(new TaskFilter(_relevant), cancellationToken)).Where(task => task.Kind == TaskKind.Agent)];
        IReadOnlyList<HealthWarning> warnings = health.Last;
        return new TaskStats(
            agentTasks.Count(task => task.Status == AgentTaskStatus.Running),
            agentTasks.Count(task => task.Status == AgentTaskStatus.Waiting),
            agentTasks.Count(task => task.Status == AgentTaskStatus.Failed && task.UpdatedAt >= since),
            agentTasks.Where(task => task.Status is AgentTaskStatus.Pending or AgentTaskStatus.Waiting && task.NextRunAt is not null).Min(task => task.NextRunAt),
            await killSwitch.IsActiveAsync(cancellationToken),
            warnings.Count,
            warnings.Count == 0 ? null : warnings.Max(warning => warning.Severity),
            AppVersion.Current);
    }

    private static DateTimeOffset LocalMidnight(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}
