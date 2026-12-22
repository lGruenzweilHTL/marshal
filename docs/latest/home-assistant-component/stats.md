---
icon: fa-solid fa-gauge-high
order: 30
description: "Show Marshal's cost, open approvals, tasks, health and schedule as sensors and a calendar in Home Assistant."
---

# Show Marshal's stats in Home Assistant

Show Marshal's cost, open approvals, tasks, health and schedule as sensors and a calendar in Home Assistant, and put them on a dashboard.

> [!NOTE]
> The stats need a Marshal version that has the stats endpoints and a token with the `stats:` scopes. Without them the integration works as before: conversations and AI tasks run, and no sensors or calendar appear. Stats never ask for a new token.

## Before you start

- The integration is [installed](installation.md) and works.
- Marshal serves `GET /api/v1/stats`. An older Marshal answers `404`, and the integration creates no sensors.

## Steps

::: steps
1. **Create a token with the preset**

   The `home-assistant` preset selects every scope the integration uses:

   ```sh
   docker compose exec marshal marshal tokens create --name home-assistant --scope home-assistant
   ```

   Or choose the preset in **Security** in the Marshal web interface. Copy the token. See [machine tokens](../guides/authentication/machine-tokens.md).

2. **Enter the token in Home Assistant**

   Open **Settings > Devices & services > Marshal**, choose **⋮ > Reconfigure**, keep the address and enter the token.

3. **Optional: choose a currency**

   Choose **Configure** and enter a currency code such as `EUR`. See [options](configuration.md#options).
:::

The entities follow the scopes of the token. Remove a scope from a new token and the matching entities disappear after the next reconfiguration. A short outage of Marshal never removes entities; they become unavailable and recover on their own.

## Entities

Every entity belongs to the Marshal device. Home Assistant reads Marshal about once a minute, with one request for all sensors.

| Entity | Unit | Scope | Meaning |
|---|---|---|---|
| `sensor.marshal_cost_today` | none or your currency | `stats:cost` | Cost of today in your time zone. |
| `sensor.marshal_cost_this_month` | none or your currency | `stats:cost` | Cost of the current month. |
| `sensor.marshal_runs_today` | none | `stats:cost` | Runs today. |
| `sensor.marshal_failed_runs_today` | none | `stats:cost` | Failed runs today. |
| `sensor.marshal_median_time_to_first_reply` | ms | `stats:cost` | Median time to the first reply over the last 24 hours. Unknown without runs. |
| `sensor.marshal_open_approvals` | none | `stats:attention` | Open approvals. Only the number; approve in Marshal. |
| `sensor.marshal_pending_input_requests` | none | `stats:attention` | Pending input requests. |
| `sensor.marshal_open_suggestions` | none | `stats:attention` | Open suggestions. |
| `sensor.marshal_unread_inbox_items` | none | `stats:attention` | Unread inbox items. |
| `sensor.marshal_running_tasks` | none | `stats:tasks` | Running tasks. |
| `sensor.marshal_waiting_tasks` | none | `stats:tasks` | Waiting tasks. |
| `sensor.marshal_failed_tasks_last_day` | none | `stats:tasks` | Tasks that failed in the last 24 hours. |
| `sensor.marshal_next_scheduled_run` | timestamp | `stats:tasks` | Next scheduled run. Unknown when none is planned. |
| `sensor.marshal_health_warnings` | none | `stats:tasks` | Number of health warnings. |
| `sensor.marshal_version` | none | `stats:tasks` | Marshal version (diagnostic entity). |
| `binary_sensor.marshal_kill_switch` | none | `stats:tasks` | On while the kill switch is active. |
| `binary_sensor.marshal_health_problem` | none | `stats:tasks` | On when there is a health warning. The attribute `severity` is `warning` or `error`. |
| `calendar.marshal_schedule` | none | `stats:schedule` | Runs of scheduled tasks. Read-only. |

Counts and the stats contain no text of approvals, notifications, tasks or warnings. The calendar shows task names, never their goals; an unnamed task is titled "Scheduled task". Each run is an event of 15 minutes, because Marshal does not predict durations.

Marshal reports costs without a currency, so the cost sensors have no unit until you set one. The currency is a label: Marshal's values are not converted. The counters of today and the month report when their period began, so long-term statistics handle the reset.

## Dashboard

Add this view to a dashboard: **Edit dashboard > ⋮ > Raw configuration editor**, then paste it under `views:`. It uses only built-in cards. Remove the cards of entities your token does not have.

```yaml
title: Marshal
path: marshal
type: sections
max_columns: 3
sections:
  - type: grid
    cards:
      - type: heading
        heading: Needs attention
        icon: mdi:bell-alert-outline
      - type: tile
        entity: sensor.marshal_open_approvals
        name: Approvals
      - type: tile
        entity: sensor.marshal_pending_input_requests
        name: Input requests
      - type: tile
        entity: sensor.marshal_open_suggestions
        name: Suggestions
      - type: tile
        entity: sensor.marshal_unread_inbox_items
        name: Inbox
  - type: grid
    cards:
      - type: heading
        heading: Tasks and health
        icon: mdi:list-status
      - type: tile
        entity: sensor.marshal_running_tasks
        name: Running
      - type: tile
        entity: sensor.marshal_waiting_tasks
        name: Waiting
      - type: tile
        entity: sensor.marshal_failed_tasks_last_day
        name: Failed (24 h)
      - type: tile
        entity: sensor.marshal_next_scheduled_run
        name: Next run
      - type: tile
        entity: binary_sensor.marshal_health_problem
        name: Health
      - type: tile
        entity: binary_sensor.marshal_kill_switch
        name: Kill switch
  - type: grid
    cards:
      - type: heading
        heading: Cost and usage
        icon: mdi:cash-multiple
      - type: tile
        entity: sensor.marshal_cost_today
        name: Cost today
      - type: tile
        entity: sensor.marshal_cost_this_month
        name: Cost this month
      - type: tile
        entity: sensor.marshal_runs_today
        name: Runs today
      - type: tile
        entity: sensor.marshal_failed_runs_today
        name: Failed runs
      - type: tile
        entity: sensor.marshal_median_time_to_first_reply
        name: First reply
      - type: history-graph
        hours_to_show: 72
        entities:
          - sensor.marshal_cost_today
  - type: grid
    cards:
      - type: heading
        heading: Schedule
        icon: mdi:calendar-clock
      - type: calendar
        initial_view: listWeek
        entities:
          - calendar.marshal_schedule
```

## Related

::: cards
- [Configure the Home Assistant component](configuration.md)
- [Machine tokens](../guides/authentication/machine-tokens.md)
- [Troubleshoot the Home Assistant component](troubleshooting.md)
:::
