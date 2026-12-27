## MODIFIED Requirements

### Requirement: Claude Code executor
The first executor SHALL run Claude Code headless (`claude -p`, stream-json) in a Docker sandbox on the executor host, with a separate clone and branch per task and a network allowlist. The sandbox SHALL be able to write only to its clone; the source repository and its git directory SHALL NOT be mounted. The container SHALL drop all capabilities, forbid new privileges and have memory and process limits.

#### Scenario: Worktree per task
- **WHEN** two coding tasks run against the same repository
- **THEN** each works in its own clone and its result is on its own branch

## ADDED Requirements

### Requirement: Sandbox output is untrusted on the host
The executor host SHALL NOT run git hooks, filters or helpers that the sandbox could have written, and SHALL NOT use a git configuration from the sandbox's files. Nested repositories in the result SHALL be left out and named in the completion notes.

#### Scenario: Planted hook
- **WHEN** a session writes a git hook, a `core.fsmonitor` setting and a filter into its clone, and a nested repository with the same
- **THEN** none of them runs on the host, and the session's normal file changes are committed to its branch
