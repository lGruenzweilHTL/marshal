# Design

## Context

See proposal.md for the motivation. What shapes the approach:

- `ApiScopes.All` is a flat set. `Policies` registers one policy per scope, and `ApiToken.Scopes` already stores a list.
- `ScopeClaimsTransformation` gives cookie principals the scopes of their roles, so a scope policy serves browser and token clients alike. New non-admin scopes reach the `user` role without extra work.
- Most read endpoints require `Policies.Human`. Their responses contain content (task goals, approval arguments, notification texts), so opening them to tokens would expose far more than a dashboard needs.
- `GET /events` only requires an authenticated caller, and the docs say so.
- `Policies.Credentials` must know every policy, or the OpenAPI document fails to generate.

## Goals / Non-Goals

**Goals:**
- One place defines scopes, groups, presets and what they contain; the API, the CLI and the web form read it.
- A token never gains access through an update.
- New live topics are closed to tokens until someone decides otherwise.

**Non-Goals:**
- Wildcard or hierarchical scope checks at request time.
- Opening existing `Human` endpoints to tokens.

## Decisions

### Groups exist only at creation time
A `ScopeCatalog` in `Marshal.Abstractions` holds standalone scopes, groups and presets, and expands names to individual scopes. Expansion happens once, in the token endpoint and the CLI, before the "does the user hold it" check and before `IApiTokenService.CreateAsync`, which keeps accepting individual scopes only. Authorization stays an exact comparison.

*Alternative:* store the group and resolve it per request, like GitHub's classic scopes. Rejected: a later version would silently widen old tokens.

### `home-assistant` is a preset, not a group
Its scopes also belong to other places (`stats`), and a scope shown twice in a form is confusing. Groups partition the scopes; presets only select.

### The catalog is served, not duplicated in the SPA
`GET /me/tokens/scopes` returns the catalog reduced to what the user holds. The SPA keeps the translated explanations and shows a scope without one by its name, so a new scope never breaks the form.

### Aggregated stats instead of opening existing endpoints
`IStatsReader` (v1: `StatsReader` in `Marshal.Api`) assembles the sections from existing interfaces: `IRunQueries`, `IApprovalQueue`, `IInputRequestQueue`, the suggestion store, `INotificationInbox`, `ITaskStore`, `IKillSwitch` and `ISystemHealth`. Only requested sections are read. The response types hold numbers, states and times, so content cannot leak through a field added to another type.

- Run counts and the median need a query that does not load runs: `IRunQueries` gets `StatsAsync(from, to)`, implemented in `EfRunQueries`. The median is computed from the recorded times of 24 hours, in memory.
- Inbox and suggestions need counts. Where only a limited list exists, the store gets a count method rather than a large limit.
- Health uses `ISystemHealth.Last`, the cheap result of the last evaluation, so polling does not trigger evaluations.

The endpoint uses a new policy `any-stats` that accepts any of the three section scopes, with its mapping in `Policies.Credentials`.

### JSON contract
Both repositories build against this shape. Sections the caller may not read are absent, not null.

```json
// GET /api/v1/stats
{
  "cost": { "today": 0.42, "month": 7.1, "runsToday": 12, "failedRunsToday": 1, "medianFirstReplyMs": 820 },
  "attention": { "approvals": 1, "inputRequests": 0, "suggestions": 2, "inbox": 3 },
  "tasks": {
    "running": 1, "waiting": 0, "failedLastDay": 0, "nextRunAt": "2026-06-02T05:00:00+00:00",
    "killSwitchActive": false, "healthWarnings": 1, "healthSeverity": "warning", "version": "1.2.3"
  }
}
// GET /api/v1/stats/schedule?from=<ISO 8601>&to=<ISO 8601>
{ "runs": [{ "taskId": "...", "name": "Briefing", "startsAt": "2026-06-02T05:00:00+00:00" }], "truncated": false }
// GET /api/v1/me/tokens/scopes
{
  "standalone": ["conversation:write", "aitasks:write"],
  "groups": [{ "name": "stats", "scopes": ["stats:cost", "stats:attention", "stats:tasks", "stats:schedule"] }],
  "presets": [{ "name": "home-assistant", "scopes": ["conversation:write", "aitasks:write", "stats:cost", "stats:attention", "stats:tasks", "stats:schedule"] }]
}
```

`medianFirstReplyMs`, `nextRunAt`, `healthSeverity` (`warning` or `error`) and a run's `name` can be null.

### Schedule occurrences come from the task triggers
`ITaskSchedule` (v1: `TaskSchedule` in `Marshal.Tasks`) lists occurrences in a range. It reuses the cron parsing of `TaskTriggers` with the owner's time zone, so the calendar and the scheduler cannot disagree. It merges tasks by time and stops at the limit, so a frequent task costs at most 500 steps. An `at` task gives one run. Runs start at the later of `from` and now.

### Live topics carry their scope
`LiveTopic` gets an optional `TokenScope`. The endpoint compares it for token principals; null means `admin` only. The check sits next to the unknown-topic check and runs before the subscription, so a refused request never sees an event.

| Topic | Token scope | Payload |
|---|---|---|
| `runs` | `stats:cost` | source, trigger, outcome, cost |
| `tasks` | `tasks:read` | task name, status, times |
| `health` | `stats:tasks` | warning texts of the instance |
| `notifications`, `conversations`, `artifacts`, `printer` | `admin` | content or device data |

### Home Assistant integration
- `runtime_data` becomes a small object with the client and an optional stats coordinator. Setup reads `/me` for the scopes and then decides which platforms' entities to create. If that fails, the entry still loads, so turns keep answering with the spoken error, and the stats are retried.
- The coordinator polls `/stats` every 60 seconds. The calendar requests the visible range on demand and takes its current event from the same refresh.
- Entities that the token no longer allows are removed from the registry at setup, so a narrower token leaves no dead entities.
- The entry's unique id is the address. Reconfiguring updates it and fails when another entry uses the new one. Entity ids depend on the entry id, so they stay.
- Calendar events last 15 minutes, because Home Assistant needs an end and Marshal does not predict durations.
- Versioning: `0.1.0` to `1.0.0` in `manifest.json` and `pyproject.toml`.

### New model-facing tools
None.

## Risks / Trade-offs

- [Scripts using `/events` with an unrelated token stop working] → A 403 that names the topic, a breaking-change note in the release, and updated docs.
- [A `health` warning text contains a host or file name] → It is limited to `stats:tasks`, and the stats endpoint itself returns only a count and severity.
- [Task names reveal habits in the calendar] → `stats:schedule` can be switched off separately; goals are never returned.
- [The preset grants more than conversation alone] → The form shows every scope of the preset, each removable.
- [Cost shown in the wrong currency] → No unit unless the user chooses one.

## Migration Plan

1. Release Marshal first. Existing tokens keep their scopes; no database migration.
2. Release `marshal-ha` 1.0.0. With an old token or an older Marshal it behaves like 0.1.0.
3. To get stats, the user creates a token with the `home-assistant` preset and enters it under Reconfigure.

Rollback: the older Marshal ignores unknown scopes in stored tokens, and the integration falls back to running without stats.
