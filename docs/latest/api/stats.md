---
icon: fa-solid fa-gauge-high
order: 50
description: "GET /api/v1/stats and /api/v1/stats/schedule return counts, states and upcoming runs for dashboards, limited by scope and free of content."
---

# Stats

`GET /api/v1/stats` returns counts and states for dashboards. `GET /api/v1/stats/schedule` lists the upcoming runs of scheduled tasks. Both return numbers, states, times and names only, never the text of a notification, approval, suggestion, task goal or health warning.

## Authorization

Each section of `/stats` needs its own [scope](authentication.md#scopes). A browser session carries the scopes of its role, so the same scopes decide for sessions and tokens.

| Scope | Allows |
|---|---|
| `stats:cost` | The `cost` section |
| `stats:attention` | The `attention` section |
| `stats:tasks` | The `tasks` section |
| `stats:schedule` | `GET /api/v1/stats/schedule` |

A caller with none of the three section scopes gets `403`. A section the caller's scopes do not allow is absent from the response, not `null`. The `stats` [scope group](../guides/authentication/machine-tokens.md#groups-and-presets) selects all four scopes.

## `GET /api/v1/stats`

```json
{
  "cost": { "today": 0.42, "month": 7.1, "runsToday": 12, "failedRunsToday": 1, "medianFirstReplyMs": 820 },
  "attention": { "approvals": 1, "inputRequests": 0, "suggestions": 2, "inbox": 3 },
  "tasks": {
    "running": 1, "waiting": 0, "failedLastDay": 0, "nextRunAt": "2026-06-02T05:00:00+00:00",
    "killSwitchActive": false, "healthWarnings": 1, "healthSeverity": "warning", "version": "1.2.3"
  }
}
```

| Section | Field | Description |
|---|---|---|
| `cost` | `today`, `month` | Cost of today and of the current month so far, in the configured price unit and without a currency. Day and month follow the user's time zone. |
| `cost` | `runsToday`, `failedRunsToday` | Runs that started today, and those that ended with an error. |
| `cost` | `medianFirstReplyMs` | Median time to the first reply of the last 24 hours. `null` when no run recorded one. |
| `attention` | `approvals`, `inputRequests` | Open approvals and pending input requests. |
| `attention` | `suggestions`, `inbox` | Open suggestions and unread inbox items. |
| `tasks` | `running`, `waiting`, `failedLastDay` | Agent tasks by state. System jobs are not counted. |
| `tasks` | `nextRunAt` | The next scheduled run of an agent task. `null` when none is scheduled. |
| `tasks` | `killSwitchActive` | Whether the kill switch is active. |
| `tasks` | `healthWarnings`, `healthSeverity` | Number of current health warnings and the highest severity (`warning` or `error`). `null` without warnings. |
| `tasks` | `version` | Marshal's version. |

## Schedule

```http
GET /api/v1/stats/schedule?from=2026-06-02T00:00:00Z&to=2026-06-09T00:00:00Z
```

```json
{ "runs": [{ "taskId": "…", "name": "Briefing", "startsAt": "2026-06-02T05:00:00+00:00" }], "truncated": false }
```

The response lists the runs of the owner's unfinished scheduled agent tasks (`cron` and `at` triggers) from `from` (inclusive) to `to` (exclusive), ordered by time. Marshal expands recurring tasks in the user's time zone, also across a daylight saving change. Event-driven tasks, system jobs and runs in the past are not listed. `name` is `null` for a task without a name. The goal is never returned.

| Limit | Value |
|---|---|
| Range | At most 62 days. A missing, empty, reversed or longer range returns `400`. |
| Runs | At most 500. `truncated` is `true` when more runs followed the last one listed. |

## Related

::: cards
- [Authentication](authentication.md)
- [Live events](live-events.md)
- [Machine tokens](../guides/authentication/machine-tokens.md)
:::
