## MODIFIED Requirements

### Requirement: Triggers and scheduler
Triggers SHALL be `now`, `at(time)`, `cron(expression)`, `event(filter, once?)` and `after(task)`. Cron and `at` times SHALL be evaluated in the owner's time zone (Cronos, DST-aware) and stored in UTC. The scheduler SHALL be a `BackgroundService` using `TimeProvider`, waking for the earliest `next_run_at`. After a run ends `done`, a `cron` task and an `event` task without `once` SHALL wait for their next occurrence; an `event` task with `once` and every other trigger SHALL end `done`. After a run ends `failed`, a `cron` task and an `event` task without `once` SHALL also wait for their next occurrence and keep the failure reason, and the owner SHALL get one `normal` notification for the first failure after a success.

#### Scenario: Cron in local time
- **WHEN** a task has `cron(0 6 * * *)` and the owner's time zone is `Europe/Vienna`
- **THEN** it runs at 06:00 Vienna time on both sides of a DST change

#### Scenario: After another task
- **WHEN** task B has `after(A)` and A finishes `done`
- **THEN** B becomes due immediately

#### Scenario: Recurring watch re-arms
- **WHEN** a watch without `once` finishes its run `done`
- **THEN** it is `waiting` for the next matching event

#### Scenario: Once-watch ends after its run
- **WHEN** a watch with `once` finishes its run `done`
- **THEN** its status is `done` and no later event makes it due

#### Scenario: Once survives a restart
- **WHEN** Marshal restarts while a once-watch is `waiting`
- **THEN** the watch is still a once-watch and ends `done` after its first run

#### Scenario: Failed scheduled run
- **WHEN** a `cron` task's run fails two times in a row
- **THEN** it is `waiting` for its next occurrence with the failure shown, and the owner got one notification

### Requirement: Kill switch
The kill switch SHALL stop all running tasks and cancel pending one-time tasks of the owner, and pause new task starts until re-enabled. Recurring tasks and tasks with a future start SHALL keep their trigger and SHALL run again after the switch is released. It SHALL be available as a web UI button and as the tool `tasks.stop_all` (safe). Its use SHALL be audited.

#### Scenario: Voice kill switch
- **WHEN** the user says "stop all background tasks" and the model calls `tasks_stop_all`
- **THEN** all running tasks are stopped and an audit event is written

#### Scenario: Schedules survive
- **WHEN** the user activates and later releases the kill switch while a daily `cron` task is `waiting` and another one is running
- **THEN** both are `waiting` for their next occurrence
