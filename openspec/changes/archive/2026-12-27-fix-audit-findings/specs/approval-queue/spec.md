## ADDED Requirements

### Requirement: Decided actions always finish
After a decision is stored, executing the action and resuming the task SHALL NOT depend on the client's connection. A failing action SHALL resume the task with a `failed` payload. After a restart, a task whose decided action never resumed it SHALL be resumed with a payload saying the result is unknown; the action SHALL NOT run again. The action SHALL run with the tool policy of the task that asked for it.

#### Scenario: Browser closed
- **WHEN** the user approves and closes the browser while the action runs
- **THEN** the action finishes and the task resumes with its result

#### Scenario: Action throws
- **WHEN** the approved tool throws
- **THEN** the task resumes with `failed` and is not left `waiting`

#### Scenario: Restart in between
- **WHEN** Marshal stops after storing an approval and before resuming the task
- **THEN** after the start the task resumes with an unknown result and the action does not run again
