# mcp-client Specification

## Purpose
Tools from Model Context Protocol servers: configuration, namespaces, failure isolation, hot reload, and taint from untrusted servers.

## Requirements

### Requirement: MCP server configuration
MCP servers SHALL be configured in `/config/mcp/*.yaml` with `id`, transport (`stdio` with command and args, or `http` with URL for streamable HTTP), optional `toolPrefix`, optional `description` (one line used for tool retrieval), optional auth header secret reference (`authTokenSecret`), `untrusted` (default false), `untrustedTools` (optional list of globs on the tool names the server reports), `pinTools` (default true) and `apps` (default false). The server id and `toolPrefix` SHALL match `[a-z][a-z0-9]*`. A server with both `untrusted: true` and a non-empty `untrustedTools` SHALL be rejected with a config error. A server with both `untrusted: true` and `apps: true` SHALL be rejected with a config error.

#### Scenario: Invalid id
- **WHEN** a server is configured with id `home_assistant`
- **THEN** that server is rejected with a config error and other servers load

#### Scenario: Conflicting trust settings
- **WHEN** a server file sets `untrusted: true` and `untrustedTools: [todo__get_items]`
- **THEN** that server is rejected with a config error naming both keys, and other servers load

#### Scenario: Pinning off
- **WHEN** a server file sets `pinTools: false`
- **THEN** changes to that server's tools take effect without approval

#### Scenario: Apps on an untrusted server
- **WHEN** a server file sets `untrusted: true` and `apps: true`
- **THEN** that server is rejected with a config error naming both keys

### Requirement: Flat namespaces
Tools from an MCP server SHALL use the server id (or `toolPrefix`) as namespace, without an `mcp.` prefix. Tool names SHALL be kept as reported, sanitized per the registry rules.

#### Scenario: HA tool id
- **WHEN** server `ha` reports tool `intent__HassTurnOn`
- **THEN** its internal id is `ha.intent__HassTurnOn` and its model-facing name is `ha_intent__HassTurnOn`

### Requirement: Failure isolation
A server that fails to start, fails discovery, collides with a reserved or existing namespace, or produces colliding tool names SHALL be rejected with a clear error; all other servers and built-in tools SHALL keep working. A server that disconnects SHALL be reconnected with backoff; its tools SHALL be hidden while it is down.

#### Scenario: Server down
- **WHEN** a configured server is unreachable
- **THEN** its tools are not in the tool list, `/health` shows a warning, and other tools work

#### Scenario: Namespace collision
- **WHEN** a server is configured with id `mail`
- **THEN** it is rejected because `mail` is reserved

### Requirement: Hot reload
Adding, changing or removing a server file SHALL take effect without restart; tool lists of running turns SHALL NOT change mid-turn.

#### Scenario: New server added
- **WHEN** a new server file is added
- **THEN** its tools appear in the tool list of the next turn

### Requirement: Untrusted servers taint runs
Tools of a server configured with `untrusted: true`, and tools whose reported name matches a glob in the server's `untrustedTools`, SHALL have `untrustedOutput`, so their results taint the run and name the server as taint source. Other tools of the server SHALL NOT taint the run. A glob in `untrustedTools` that matches none of the server's tools after discovery SHALL be shown as a warning for that server on the config view and `/health`.

#### Scenario: Web search server
- **WHEN** a run calls a tool of an untrusted server
- **THEN** the run is tainted with source `mcp:<id>`

#### Scenario: Reading a shared to-do list
- **WHEN** server `ha` has `untrustedTools: [todo__get_items]` and a run calls `ha_todo__get_items`
- **THEN** the result is wrapped as untrusted data and the run is tainted with source `mcp:ha`

#### Scenario: Home control stays trusted
- **WHEN** server `ha` has `untrustedTools: [todo__get_items]` and a run calls `ha_intent__HassTurnOn`
- **THEN** the run is not tainted

#### Scenario: Glob matches no tool
- **WHEN** server `ha` has `untrustedTools: [todo__get_itemz]` and reports no tool with that name
- **THEN** the server's tools load, and the config view and `/health` show a warning naming the glob

#### Scenario: Hot reload of untrusted tools
- **WHEN** `untrustedTools` is added to a running server's file
- **THEN** the next turn's tools of that server are marked according to the new list

### Requirement: Protocol versions
The client SHALL use MCP protocol revision 2026-07-28 with servers that support it and SHALL fall back to the newest revision a server supports among 2025-11-25 and 2025-06-18. It SHALL NOT declare sampling, roots or logging support. When a list result carries `ttlMs`, the client SHALL NOT re-list that server's tools before the time has passed unless a change notification arrives.

#### Scenario: Older server
- **WHEN** a server supports only 2025-06-18
- **THEN** the server connects and its tools are listed

#### Scenario: No deprecated capabilities
- **WHEN** the client connects to any server
- **THEN** it declares no sampling, roots or logging capability

### Requirement: Tool pinning
For servers with `pinTools: true`, the system SHALL store a fingerprint of each tool (SHA-256 over the canonical JSON of name, title, description, input schema, output schema and annotations). On a server's first successful discovery, when no pins exist for its id, all its tools SHALL be pinned as approved. On later discoveries, a tool without a pin (`new`) or with a different fingerprint (`changed`) SHALL wait for approval: it SHALL be hidden and denied, while the server's unchanged tools keep working. A tool that disappears SHALL keep its pin; if it returns unchanged, it SHALL be approved again. Each new waiting tool SHALL raise the health warning `mcp.tool_pending` and SHALL notify the instance owner with priority `normal`.

#### Scenario: First connect
- **WHEN** server `paperless` is discovered for the first time with five tools
- **THEN** all five tools are pinned as approved and visible

#### Scenario: Changed description
- **WHEN** `paperless.search` later reports a different description
- **THEN** `paperless_search` is hidden, the other four tools stay visible, a health warning appears and the owner is notified

#### Scenario: Schema change
- **WHEN** a tool's input schema gains a property
- **THEN** the tool waits for approval like a changed description

### Requirement: Server tasks
The client SHALL declare the tasks extension. When a tool call returns a task handle, the system SHALL create a waiting agent task (owner, origin session and satellite, goal naming the server and tool) and return a tool result saying the work continues in the background. The system SHALL poll the server's task status (respecting the server's poll interval, at least every 5 seconds and at most every 5 minutes with backoff) and, when the task completes, fails or is cancelled, SHALL resume the waiting task with the outcome as an untrusted or trusted tool result according to the tool's trust. Input requests during a server task SHALL be handled as pending input requests. Cancelling the Marshal task SHALL cancel the server task when the server supports it.

#### Scenario: Long export
- **WHEN** a server's `export_report` call returns a task handle
- **THEN** the turn's reply says the export continues in the background, and when the server reports completion the waiting task runs and delivers the result through its deliveries

#### Scenario: Server task fails
- **WHEN** the server reports the task failed
- **THEN** the waiting task resumes with the failure and delivers a short message saying so

### Requirement: Trace context propagation
Every request to an MCP server SHALL carry the W3C trace context in `_meta` (`traceparent`, and `tracestate` when present) of an MCP client span for the request that is a child of the current `execute_tool` span, so that a tracing server's spans join the run's trace. Requests made outside a run (tool listing, discovery) SHALL carry the context of the current span when there is one.

#### Scenario: Tool call carries traceparent
- **WHEN** a run calls `ha_HassTurnOn`
- **THEN** the MCP request's `_meta` contains a `traceparent` whose trace id equals the run's trace id and whose parent is the request's MCP client span, a child of the tool call's span

### Requirement: App resources
For servers with `apps: true`, the client SHALL read `ui://` resources named by a tool's MCP Apps metadata with `resources/read` when the tool is called in a web turn, and SHALL cache them per server for the result's `ttlMs` (default 5 minutes). A tool's `ui://` metadata SHALL be part of its pin fingerprint.

#### Scenario: Changed UI resource reference
- **WHEN** a pinned tool's `ui://` resource URI changes
- **THEN** the tool waits for approval like any changed tool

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

### Requirement: Tools that act
A discovered MCP tool SHALL count as acting on devices unless the server annotates it as read-only and the server is not configured `untrusted: true`. A tool without the annotation SHALL count as acting.

#### Scenario: State lookup after reading mail
- **WHEN** a run that read mail calls a tool the server annotates as read-only
- **THEN** taint does not require confirmation for it

#### Scenario: Missing annotation
- **WHEN** a server reports a tool without a read-only annotation
- **THEN** the tool counts as acting

#### Scenario: Untrusted server claims read-only
- **WHEN** a server with `untrusted: true` annotates a tool as read-only
- **THEN** the tool still counts as acting
