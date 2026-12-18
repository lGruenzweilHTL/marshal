# plugin-runtime Specification

## Purpose
Runs the scripts of approved plugins so that they can only do what their manifest declares, and so that a faulty script
cannot harm the rest of Marshal.

## Requirements

### Requirement: Calls go through the guard
Plugin tools SHALL be executed only through the same guard, confirmation, recording and audit path as every other tool. The confirmation text SHALL show the tool id and the real arguments and SHALL NOT contain text produced by the plugin's script.

#### Scenario: Confirmation text
- **WHEN** the model calls the `confirm` tool `sunshade.set` with `position: 40`
- **THEN** the pending action names `sunshade.set` and `position: 40`, and the script has not run

### Requirement: Sandbox
A plugin script SHALL only have the JavaScript language, its arguments, its settings and the functions Marshal provides. It SHALL have no access to files, processes, environment variables, .NET types, other modules, or network functions other than Marshal's. Code created from text at runtime SHALL be refused.

#### Scenario: Import
- **WHEN** a script imports another module
- **THEN** the plugin is rejected when it is loaded

#### Scenario: Code from text
- **WHEN** a script calls `eval` or builds a function from a string
- **THEN** the call fails and the text is not executed

### Requirement: Calls are independent
Each tool call SHALL start from a fresh script state. Nothing a script stores in variables SHALL be visible to another call, plugin, session or user.

#### Scenario: Global variable
- **WHEN** a tool writes a value to a global variable and is called again
- **THEN** the second call does not see the value

### Requirement: Resource limits
Every call SHALL be bounded in total time including HTTP, script memory, executed statements, call depth and regular expression time, and the number of plugin calls running at once SHALL be bounded. The limits SHALL be fixed by Marshal; neither the manifest nor the settings SHALL raise them. A script SHALL NOT be able to catch or delay the end of a call that hit a limit.

#### Scenario: Endless loop
- **WHEN** a script loops forever, also inside `try`/`catch`/`finally`
- **THEN** the call fails with `plugin.limit` within the time limit and other turns keep running

#### Scenario: Memory
- **WHEN** a script keeps allocating memory, or asks for one very large buffer
- **THEN** the call fails without the process exceeding the memory limit by more than a small margin

#### Scenario: Cancelled turn
- **WHEN** the user cancels the turn while a plugin waits for a server
- **THEN** the request is aborted and the script ends

### Requirement: Bounded results
A tool's result SHALL be text or a JSON value. Building the result SHALL be bounded in size and time like the call itself; a result over the limit SHALL fail with `plugin.output_too_large` and SHALL NOT be cut.

#### Scenario: Small script, huge result
- **WHEN** a script returns a small nested structure that expands to gigabytes of JSON
- **THEN** the call fails with `plugin.output_too_large` without building the whole text

### Requirement: Declared connections only
Scripts SHALL send HTTP requests only to a declared connection, with a path and query relative to its URL. A request that would leave the connection's scheme, host, port or base path SHALL be refused before anything is sent. Redirects SHALL NOT be followed. The number of requests per call and the size of each response SHALL be bounded.

#### Scenario: Full URL
- **WHEN** a script passes `https://other.example/` or `//other.example/` as the path
- **THEN** the request is refused and no host is contacted

#### Scenario: Climbing out of the base path
- **WHEN** the connection URL is `https://api.example/v1/` and the path is `../admin` or an encoded form of it
- **THEN** the request is refused

#### Scenario: Redirect
- **WHEN** the server answers with a redirect to another host
- **THEN** the script gets the redirect status and the other host is not contacted

### Requirement: Declared methods only
A tool SHALL only send requests with the HTTP methods its manifest entry declares.

#### Scenario: Undeclared write
- **WHEN** a tool with only `GET` sends a `POST`
- **THEN** the request is refused before it is sent and the call fails

### Requirement: Credentials stay outside the script
Marshal SHALL add a connection's authentication to each request from the secret store. Scripts SHALL NOT be able to read a secret value or name, nor set authentication, cookie or host headers. Secret values and authenticated URLs SHALL NOT appear in errors, logs, run records or results that Marshal produces.

#### Scenario: Script looks for the token
- **WHEN** a script returns everything it can reach, including its settings and the response object
- **THEN** the result contains neither the secret's value nor its name

#### Scenario: Key in the query
- **WHEN** a connection authenticates by query parameter and the server is unreachable
- **THEN** the error and the log do not contain the parameter's value

#### Scenario: Replaced secret
- **WHEN** the secret's value is replaced in the secret store
- **THEN** the next call uses the new value without a restart

### Requirement: Certificate pinning
When a connection sets `certificateFingerprint`, the server certificate SHALL be accepted only if its SHA-256 fingerprint matches, regardless of its chain; otherwise standard validation SHALL apply.

#### Scenario: Wrong certificate
- **WHEN** the server presents a certificate with another fingerprint
- **THEN** the call fails as unavailable and no request data is sent

### Requirement: Plugin errors
A script SHALL be able to end a call with an error code and message; the code SHALL be prefixed with the tool's namespace. A connection failure the script does not handle SHALL end the call with `<namespace>.unavailable`, and any other unhandled script error with `plugin.failed`. Details SHALL be logged with the plugin id.

#### Scenario: Server down
- **WHEN** the server of an `infra` tool is unreachable and the script does not handle it
- **THEN** the tool fails with `infra.unavailable`

#### Scenario: Script bug
- **WHEN** a script reads a property of `undefined`
- **THEN** the tool fails with `plugin.failed`, the turn continues, and the log names plugin, tool and script line

### Requirement: Error text cannot smuggle content
For a tool whose output is untrusted, error text written by the script SHALL NOT reach the model; the model SHALL get the error code and a message written by Marshal.

#### Scenario: Instructions in an error
- **WHEN** an untrusted tool fails with a message copied from a web response
- **THEN** the model sees the code and Marshal's own message, and the copied text is only in the log

### Requirement: Untrusted by default
Results of plugin tools SHALL be wrapped as untrusted data and SHALL taint the run with source `plugin:<id>`, unless the approved manifest declares the tool's output as trusted.

#### Scenario: Undeclared trust
- **WHEN** a run calls a plugin tool that does not declare `trustedOutput`
- **THEN** the run is tainted with source `plugin:sunshade`

#### Scenario: Infrastructure status
- **WHEN** a run calls `infra.guests`
- **THEN** the run is not tainted
