using System.Security.Claims;
using Marshal.Abstractions;
using Marshal.Abstractions.Tasks;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Auth;
using Marshal.Api.Problems;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Marshal.Api.Stats;

/// <summary>
/// <c>GET /stats</c> and <c>GET /stats/schedule</c>: read-only counts, states and upcoming runs for dashboards, limited
/// by the stats scopes and free of user content. Browser sessions are authorized by the same scopes as tokens.
/// </summary>
internal static class StatsEndpoints
{
    private const int MaxScheduleDays = 62;

    public static RouteGroupBuilder MapStatsEndpoints(this RouteGroupBuilder group)
    {
        RouteGroupBuilder stats = group.MapGroup("/stats").WithTags("Stats");
        stats.MapGet("/", GetAsync).RequireAuthorization(Policies.AnyStats).WithName("GetStats")
            .WithDescription("Counts and states for dashboards: cost and usage (stats:cost), what needs attention (stats:attention) and tasks and health (stats:tasks). Needs at least one of these scopes; a section the scopes do not allow is absent. Never contains texts.");
        stats.MapGet("/schedule", GetScheduleAsync).RequireAuthorization(ApiScopes.StatsSchedule).WithName("GetStatsSchedule")
            .WithDescription($"Upcoming runs of scheduled tasks from `from` (inclusive) to `to` (exclusive), at most {MaxScheduleDays} days and {TaskScheduleResult.MaxRuns} runs, in the user's time zone for recurring tasks.");
        return group;
    }

    private static async Task<Ok<StatsResponse>> GetAsync(ClaimsPrincipal user, IStatsReader reader, CancellationToken ct)
    {
        IReadOnlySet<string> scopes = user.Scopes();
        StatsSections sections = StatsSections.None;
        if (scopes.Contains(ApiScopes.StatsCost))
            sections |= StatsSections.Cost;
        if (scopes.Contains(ApiScopes.StatsAttention))
            sections |= StatsSections.Attention;
        if (scopes.Contains(ApiScopes.StatsTasks))
            sections |= StatsSections.Tasks;

        return TypedResults.Ok(await reader.ReadAsync(sections, ct));
    }

    private static async Task<Results<Ok<ScheduleResponse>, ProblemHttpResult>> GetScheduleAsync(DateTimeOffset? from, DateTimeOffset? to, ITaskSchedule schedule, CancellationToken ct)
    {
        if (from is not { } start || to is not { } end)
            return new Error("stats.range_required", "from and to are required (ISO 8601).", ErrorType.Validation).ToProblem();
        if (end <= start)
            return new Error("stats.invalid_range", "to must be after from.", ErrorType.Validation).ToProblem();
        if (end - start > TimeSpan.FromDays(MaxScheduleDays))
            return new Error("stats.range_too_long", $"The range is at most {MaxScheduleDays} days.", ErrorType.Validation).ToProblem();

        TaskScheduleResult result = await schedule.ListAsync(start, end, ct);
        return TypedResults.Ok(new ScheduleResponse([.. result.Runs.Select(run => new ScheduledRunResponse(run.TaskId, run.Name, run.StartsAt))], result.Truncated));
    }
}

/// <summary>Upcoming runs of scheduled tasks.</summary>
/// <param name="Runs">Runs ordered by time.</param>
/// <param name="Truncated">True when more runs followed the last one listed.</param>
public sealed record ScheduleResponse(IReadOnlyList<ScheduledRunResponse> Runs, bool Truncated);

/// <summary>One upcoming run; never the task's goal.</summary>
/// <param name="TaskId">The task.</param>
/// <param name="Name">The task's name; null when it has none.</param>
/// <param name="StartsAt">When the run is due.</param>
public sealed record ScheduledRunResponse(TaskId TaskId, string? Name, DateTimeOffset StartsAt);
