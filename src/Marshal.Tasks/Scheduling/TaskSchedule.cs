using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Tasks;

namespace Marshal.Tasks.Scheduling;

/// <summary>
/// <see cref="ITaskSchedule"/> from the task triggers. Cron expressions are expanded with the same parsing and the
/// same owner time zone the scheduler uses, so a calendar and the scheduler cannot disagree.
/// </summary>
public sealed class TaskSchedule(ITaskStore tasks, IUserProfileProvider profiles, IExecutionContextAccessor executionContext, TimeProvider timeProvider) : ITaskSchedule
{
    private static readonly AgentTaskStatus[] _unfinished = [AgentTaskStatus.Pending, AgentTaskStatus.Running, AgentTaskStatus.Waiting];

    public async Task<TaskScheduleResult> ListAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        OwnerId owner = executionContext.Current?.OwnerId ?? throw new InvalidOperationException("The schedule is read without an execution context.");
        TimeZoneInfo zone = await profiles.TimeZoneAsync(owner, cancellationToken);
        DateTimeOffset start = DateTimeOffset.Compare(from, timeProvider.GetUtcNow()) >= 0 ? from : timeProvider.GetUtcNow();
        if (start >= to)
            return new TaskScheduleResult([], false);

        IReadOnlyList<TaskRecord> unfinished = await tasks.ListAsync(new TaskFilter(_unfinished), cancellationToken);
        var sources = new List<(TaskRecord Task, IEnumerator<DateTimeOffset> Times)>();
        foreach (TaskRecord task in unfinished.Where(candidate => candidate.Kind == TaskKind.Agent))
        {
            IEnumerable<DateTimeOffset> times = TaskTriggers.Occurrences(task.Trigger, start, to, zone);
            sources.Add((task, times.GetEnumerator()));
        }

        try
        {
            // Merge the tasks' lazy occurrence streams by time; a frequent task costs at most MaxRuns + 1 steps.
            var queue = new PriorityQueue<int, (DateTimeOffset Time, Guid Task)>();
            for (int i = 0; i < sources.Count; i++)
            {
                if (sources[i].Times.MoveNext())
                    queue.Enqueue(i, (sources[i].Times.Current.ToUniversalTime(), sources[i].Task.Id.Value));
            }

            var runs = new List<ScheduledRun>();
            while (queue.TryDequeue(out int index, out (DateTimeOffset Time, Guid Task) next))
            {
                if (runs.Count == TaskScheduleResult.MaxRuns)
                    return new TaskScheduleResult(runs, true);

                runs.Add(new ScheduledRun(sources[index].Task.Id, sources[index].Task.Name, next.Time));
                if (sources[index].Times.MoveNext())
                    queue.Enqueue(index, (sources[index].Times.Current.ToUniversalTime(), sources[index].Task.Id.Value));
            }

            return new TaskScheduleResult(runs, false);
        }
        finally
        {
            foreach ((_, IEnumerator<DateTimeOffset> times) in sources)
                times.Dispose();
        }
    }
}
