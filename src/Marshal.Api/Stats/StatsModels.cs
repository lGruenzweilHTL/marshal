using System.Text.Json.Serialization;
using Marshal.Abstractions.Health;

namespace Marshal.Api.Stats;

/// <summary>
/// The sections of <c>GET /stats</c>. Numbers, states, times and the version only: never the text of a notification,
/// approval, suggestion, task or health warning. A section the caller may not read is absent.
/// </summary>
/// <param name="Cost">Cost and usage; present with <c>stats:cost</c>.</param>
/// <param name="Attention">What waits for the user; present with <c>stats:attention</c>.</param>
/// <param name="Tasks">Background tasks and health; present with <c>stats:tasks</c>.</param>
public sealed record StatsResponse(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CostStats? Cost,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AttentionStats? Attention,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TaskStats? Tasks);

/// <summary>Cost and usage. Day and month follow the user's time zone; costs are in the configured price unit, without a currency.</summary>
/// <param name="Today">Cost of today.</param>
/// <param name="Month">Cost of the current month so far.</param>
/// <param name="RunsToday">Runs that started today.</param>
/// <param name="FailedRunsToday">Of those, runs that ended with an error.</param>
/// <param name="MedianFirstReplyMs">Median milliseconds to the first reply over the last 24 hours; null when no run recorded one.</param>
public sealed record CostStats(decimal Today, decimal Month, int RunsToday, int FailedRunsToday, int? MedianFirstReplyMs);

/// <summary>Counts of what waits for the user.</summary>
/// <param name="Approvals">Open approvals.</param>
/// <param name="InputRequests">Pending input requests.</param>
/// <param name="Suggestions">Open suggestions.</param>
/// <param name="Inbox">Unread inbox items.</param>
public sealed record AttentionStats(int Approvals, int InputRequests, int Suggestions, int Inbox);

/// <summary>Background tasks, kill switch, health summary and version.</summary>
/// <param name="Running">Running agent tasks.</param>
/// <param name="Waiting">Waiting agent tasks.</param>
/// <param name="FailedLastDay">Agent tasks that failed in the last 24 hours.</param>
/// <param name="NextRunAt">The next scheduled run of an agent task; null when none is scheduled.</param>
/// <param name="KillSwitchActive">Whether the kill switch is active.</param>
/// <param name="HealthWarnings">Number of current health warnings.</param>
/// <param name="HealthSeverity">Highest severity (<c>warning</c> or <c>error</c>); null without warnings.</param>
/// <param name="Version">Marshal's version.</param>
public sealed record TaskStats(int Running, int Waiting, int FailedLastDay, DateTimeOffset? NextRunAt, bool KillSwitchActive, int HealthWarnings, HealthSeverity? HealthSeverity, string Version);
