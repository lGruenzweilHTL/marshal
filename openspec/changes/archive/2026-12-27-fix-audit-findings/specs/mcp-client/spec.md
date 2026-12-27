## ADDED Requirements

### Requirement: Error results are untrusted output
Error text from an MCP server SHALL be wrapped and SHALL taint the run exactly like a successful result of the same tool.

#### Scenario: Instructions in an error
- **WHEN** an untrusted server answers a call with an error whose text contains instructions
- **THEN** the model sees the text as untrusted data and the run is tainted

### Requirement: Approval names the reviewed definition
A tool decision MAY name the fingerprint that was reviewed, and the web UI SHALL always send it; when the waiting definition differs the decision SHALL fail with 409 and code `mcp.tool_changed`. A frozen call SHALL NOT run when its tool is no longer approved or has another definition than when it was frozen.

#### Scenario: Changed during review
- **WHEN** a tool changes again after the user opened its approval and the user approves
- **THEN** the decision fails with 409 and the tool stays hidden

#### Scenario: Changed after freezing
- **WHEN** a pending action's tool changes before the user approves the action
- **THEN** the call does not run and the task resumes with the failure
