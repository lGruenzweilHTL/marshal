# stats Specification

## Purpose

Read-only counts, states and the task schedule that machine clients such as Home Assistant can show on dashboards, limited by scope and free of user content.

## Requirements

### Requirement: Stats endpoint
`GET /api/v1/stats` SHALL return the sections `cost`, `attention` and `tasks` for the current owner. Each section SHALL require its scope (`stats:cost`, `stats:attention`, `stats:tasks`); a section the caller's scopes do not allow SHALL be absent. A caller with none of these scopes SHALL get 403. Browser sessions SHALL be authorized by the same scopes.

#### Scenario: All sections
- **WHEN** a token with `stats:cost`, `stats:attention` and `stats:tasks` calls the endpoint
- **THEN** the response contains the three sections

#### Scenario: One scope removed
- **WHEN** a token has `stats:attention` and `stats:tasks` but not `stats:cost`
- **THEN** the response has no `cost` section and the other two are present

#### Scenario: No stats scope
- **WHEN** a token with only `conversation:write` calls the endpoint
- **THEN** the response is 403

#### Scenario: Other owner
- **WHEN** owner B has open approvals and a token of owner A calls the endpoint
- **THEN** B's approvals are not counted

### Requirement: No content in stats
The stats endpoint SHALL return only numbers, states, times and the Marshal version. It SHALL NOT return texts of notifications, approvals, suggestions, tasks, health warnings or conversations.

#### Scenario: Approval details stay in Marshal
- **WHEN** an approval to unlock a door is open
- **THEN** the `attention` section reports one open approval and neither the tool nor its arguments

### Requirement: Cost section
The `cost` section SHALL contain the cost of today and of the current month, the number of runs and of failed runs today, and the median time to first reply of the last 24 hours. Day and month SHALL follow the user's time zone. The median SHALL be null when no run has recorded a time. Costs SHALL be in the configured price unit, without a currency.

#### Scenario: Month in the user's time zone
- **WHEN** a run took place on 1 June at 00:30 in the user's time zone, which is still 31 May in UTC
- **THEN** its cost counts for June

#### Scenario: No runs yet
- **WHEN** no run was recorded in the last 24 hours
- **THEN** the median is null, and today's run count and cost are 0

### Requirement: Attention section
The `attention` section SHALL contain the number of open approvals, of pending input requests, of open suggestions and of unread inbox items.

#### Scenario: Approval decided
- **WHEN** one of two open approvals is rejected
- **THEN** the next response reports one open approval

### Requirement: Tasks section
The `tasks` section SHALL contain the number of running tasks, of waiting tasks and of tasks that failed in the last 24 hours, the next scheduled run, whether the kill switch is active, the number of health warnings and their highest severity, and the Marshal version. System jobs SHALL NOT be counted as tasks.

#### Scenario: Kill switch
- **WHEN** the user activates the kill switch
- **THEN** the next response reports it as active

#### Scenario: Healthy
- **WHEN** there are no health warnings
- **THEN** the warning count is 0 and the highest severity is null

### Requirement: Schedule endpoint
`GET /api/v1/stats/schedule?from=&to=` SHALL require `stats:schedule` and SHALL list the runs of the owner's unfinished scheduled agent tasks in the range `from` (inclusive) to `to` (exclusive), ordered by time, each with task id, task name and start time. Recurring tasks SHALL be expanded in the user's time zone. Event-driven tasks, system jobs and past runs SHALL NOT be listed.

#### Scenario: Daily briefing
- **WHEN** a task runs every day at 07:00 and a client asks for the next seven days
- **THEN** the response lists seven runs at 07:00 in the user's time zone, also across a daylight saving change

#### Scenario: Unnamed task
- **WHEN** a scheduled task has no name
- **THEN** its name is null and its goal is not returned

#### Scenario: Missing scope
- **WHEN** a token has the other stats scopes but not `stats:schedule`
- **THEN** the response is 403

### Requirement: Schedule limits
The schedule range SHALL be at most 62 days; a longer, empty or reversed range SHALL be rejected with 400. A response SHALL contain at most 500 runs and SHALL say whether it was cut off.

#### Scenario: Frequent task
- **WHEN** a task runs every five minutes and a client asks for 30 days
- **THEN** the response contains the earliest 500 runs and is marked as truncated

#### Scenario: Range too long
- **WHEN** a client asks for 90 days
- **THEN** the response is 400 and names the limit
