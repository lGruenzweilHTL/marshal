## MODIFIED Requirements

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
