# task-system Specification

## Purpose
Durable background tasks: triggers, the scheduler and worker pool, wakeups, budgets and limits, the kill switch and the task tools.

## Requirements

### Requirement: Durable tasks
Tasks SHALL be stored in SQLite with owner, parent, `created_by` (`user` | `task` | `system`), kind (`agent` | `system`), goal, template, tool policy (agent tasks: a list of tool id globs), optional project id, optional origin satellite, trigger, status (`pending`, `running`, `waiting`, `done`, `failed`, `cancelled`), next run time, notes, budget and spend, deliveries, optional quiet-hours override, optional name (unique per owner), result (`speech`, `body`) and depth. Tasks SHALL survive restarts.

#### Scenario: Restart
- **WHEN** Marshal restarts while a task is `waiting` with a future `at` trigger
- **THEN** the task runs at its trigger time after the restart

#### Scenario: Duplicate name
- **WHEN** a second task named `briefing` is created for the same owner
- **THEN** creation fails with a validation error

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

### Requirement: Headless runs and wakeups
Each run SHALL execute the agent loop headless as the task's owner, with the task's template, project and origin satellite policy, and background tool rules (advisor visible, confirm-tier → approval queue). A run that ends with a new trigger SHALL set status `waiting`; the resumed run SHALL get goal, notes and trigger payload, not the previous transcript.

#### Scenario: Wakeup without transcript
- **WHEN** a task resumes after `tasks.schedule_wakeup`
- **THEN** the model input contains goal, notes and trigger payload, and no messages from the previous run

#### Scenario: Origin satellite policy
- **WHEN** a task created from a satellite with `denyTools: [mail.*]` runs
- **THEN** no `mail_*` tool is visible in any of its runs or its child tasks' runs

### Requirement: Worker pool
At most N task runs (configurable) SHALL execute concurrently; due tasks beyond N SHALL wait in order of `next_run_at`.

#### Scenario: Pool full
- **WHEN** N runs are active and another task becomes due
- **THEN** it starts when a worker becomes free

### Requirement: Budgets and limits
Each task SHALL have a budget (tokens, cost, steps, wall time, runs); child tasks SHALL draw from the parent's budget. A global daily cost cap SHALL stop new runs when reached. Recursion depth (default 3), fan-out per task and minimum wakeup interval (default 5 minutes, per template) SHALL be enforced server-side. Costs SHALL be computed with the same price table as the cost view.

#### Scenario: Budget exhausted
- **WHEN** a run exceeds its task's cost budget
- **THEN** the run stops, the task is `failed` with reason `budget_exceeded`

#### Scenario: Wakeup too soon
- **WHEN** a task schedules a wakeup 1 minute ahead with a 5-minute minimum
- **THEN** the call fails with a validation error

### Requirement: Kill switch
The kill switch SHALL stop all running tasks and cancel pending one-time tasks of the owner, and pause new task starts until re-enabled. Recurring tasks and tasks with a future start SHALL keep their trigger and SHALL run again after the switch is released. It SHALL be available as a web UI button and as the tool `tasks.stop_all` (safe). Its use SHALL be audited.

#### Scenario: Voice kill switch
- **WHEN** the user says "stop all background tasks" and the model calls `tasks_stop_all`
- **THEN** all running tasks are stopped and an audit event is written

#### Scenario: Schedules survive
- **WHEN** the user activates and later releases the kill switch while a daily `cron` task is `waiting` and another one is running
- **THEN** both are `waiting` for their next occurrence

### Requirement: Task tools
The system SHALL provide:
- `tasks.create`, `tasks.schedule_wakeup`, `tasks.watch(eventFilter, goal, once?)` — safe, `persists` (confirm in tainted runs); an `overrideQuietHoursUntil` argument makes the call confirm with reason `quiet_hours_override`. `once` (default `false`) makes the watch fire on its first matching event only.
- `tasks.update(task, goal?, trigger?, deliver?, template?)` — safe, `persists`; cannot change owner, budget or origin satellite; `overrideQuietHoursUntil` → confirm
- `tasks.run_now(task)` — safe; runs an existing task with its normal budget, deliveries and conditions
- `tasks.list`, `tasks.status(task)`, `tasks.cancel(task)` — safe; `task` accepts an id or name; watches show whether they are `once`
- `tasks.stop_all` — safe
- `tasks.run_executor(executor, spec, onDoneGoal)` — confirm

#### Scenario: Status by name
- **WHEN** the model calls `tasks_status` with `briefing`
- **THEN** the owner's task named `briefing` is returned with its latest result and its age

#### Scenario: Reminder after reading mail
- **WHEN** a run that read mail calls `tasks_create`
- **THEN** a pending action is created whose reason names mail as the source of the prompt-injection risk

#### Scenario: One-off location reminder
- **WHEN** the model calls `tasks_watch` with filter `source: ha, entity: person.lukas, to: Hornbach`, goal "remind to buy wall plugs" and `once: true`
- **THEN** a watch is created whose trigger is `event` with `once`, and the task list shows it as a once-watch

#### Scenario: Once is not a boolean
- **WHEN** the model calls `tasks_watch` with `once: "yes"`
- **THEN** the call fails with a validation error and no task is created

### Requirement: System tasks
Tasks of kind `system` SHALL run registered C# jobs without an agent loop and without model tokens.

#### Scenario: No tokens
- **WHEN** a system task runs
- **THEN** its run records no model call and zero cost

### Requirement: Task tool policy
When an agent task is created, the system SHALL freeze its tool policy: the `tools` argument if given, otherwise the tools of the template's allowlist whose namespace is a core namespace or was loaded in the creating session. A `tools` argument SHALL only contain globs that match tools of the template's allowlist; others SHALL fail validation. A task created without a session (web UI, configuration) SHALL get the template's allowlist. Every run of the task, and every subagent it starts, SHALL see and call only tools inside the policy. `tasks.update` SHALL NOT change the policy; only a user action in the web UI SHALL, and the change SHALL be audited. A task created before this requirement SHALL behave as if its policy were the template's allowlist. The confirmation text of a task creation SHALL list the policy. A task creation that waits for confirmation or approval SHALL freeze the listed policy with the action, and the created task SHALL get exactly that policy; a creation whose policy cannot be derived SHALL be refused before it is asked.

#### Scenario: Derived policy
- **WHEN** a turn that loaded `printer` creates a task with template `default` without `tools`
- **THEN** the task's policy contains the core namespaces' tools and the printer tools, and its runs cannot see mail tools

#### Scenario: Narrowing argument
- **WHEN** `tasks_create` is called with `tools: [printer.status, notifications.notify]`
- **THEN** the task's runs see only those two tools (plus nothing else)

#### Scenario: Widening rejected
- **WHEN** `tasks_create` is called with `tools: [mail.*]` and the template does not allow mail tools
- **THEN** the call fails with a validation error and no task is created

#### Scenario: Model cannot widen later
- **WHEN** a run calls `tasks_update` with a `tools` argument
- **THEN** the call fails with a validation error naming `tools`

#### Scenario: Confirmed creation keeps the listed tools
- **WHEN** a tainted turn that loaded only `mail` asks to create a task, the confirmation lists the derived tools, and the user says yes
- **THEN** the task's policy is exactly the listed one

#### Scenario: Widening refused before the question
- **WHEN** a run that needs approval calls `tasks_create` with `tools` outside its own policy
- **THEN** the call fails with a validation error and nothing waits for approval

### Requirement: Task preparation
An agent task with a `cron` trigger MAY declare `prepare: { before, goal }`, where `before` is a duration (at most 12 hours). The system SHALL run a preparation run of the task `before` ahead of each scheduled run, with the task's template, tool policy and budget, and the preparation `goal`. The preparation run's result `body` SHALL be stored as the task's prepared notes together with its taint sources. The next main run SHALL receive the prepared notes in its context and SHALL be tainted with their taint sources. Prepared notes SHALL be discarded after the main run or when they are older than `before` plus one hour. A failed preparation SHALL NOT stop the main run.

#### Scenario: Briefing prepared at night
- **WHEN** the briefing task runs at 06:00 with `prepare: { before: 3h, goal: "Collect today's appointments and the top news" }`
- **THEN** a preparation run happens at 03:00, and the 06:00 run sees its notes

#### Scenario: Taint carries over
- **WHEN** the preparation run read calendar events
- **THEN** the main run starts tainted with source `calendar`

#### Scenario: Preparation failed
- **WHEN** the preparation run fails
- **THEN** the main run runs at its time without prepared notes
