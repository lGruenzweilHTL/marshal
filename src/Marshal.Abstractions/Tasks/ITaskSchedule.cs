namespace Marshal.Abstractions.Tasks;

/// <summary>
/// The upcoming runs of the current owner's scheduled tasks, for clients that show a calendar. Only times and names;
/// never goals or other task content.
/// </summary>
public interface ITaskSchedule
{
    /// <summary>
    /// Runs of unfinished scheduled agent tasks (<c>cron</c> and <c>at</c> triggers) from <paramref name="from"/>
    /// (inclusive) to <paramref name="to"/> (exclusive), earliest first, at most <see cref="TaskScheduleResult.MaxRuns"/>.
    /// Runs before now are not listed. Event-driven tasks and system jobs are left out.
    /// </summary>
    Task<TaskScheduleResult> ListAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);
}

/// <summary>One upcoming run.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="Name">The task's name; null when it has none.</param>
/// <param name="StartsAt">When the run is due.</param>
public sealed record ScheduledRun(TaskId TaskId, string? Name, DateTimeOffset StartsAt);

/// <summary>Upcoming runs, possibly cut off.</summary>
/// <param name="Runs">The earliest runs, ordered by time.</param>
/// <param name="Truncated">True when more runs followed the last one listed.</param>
public sealed record TaskScheduleResult(IReadOnlyList<ScheduledRun> Runs, bool Truncated)
{
    /// <summary>The most runs one result holds.</summary>
    public const int MaxRuns = 500;
}
