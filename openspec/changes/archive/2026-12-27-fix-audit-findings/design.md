# Design

## D1 Passkeys need a browser session
All passkey management endpoints use the existing human policy (`Policies.Human`), so token principals get 403. New: list (id, name, created) and remove, additions to v1 under `/auth/local/passkeys`. Removing the last way to sign in (no password, no external login, no other passkey) is refused with 409. The security page lists and removes passkeys. The antiforgery check stays.

## D2 Lockout is for passwords
A locked account refuses passwords only. Passkey sign-in and `SessionRevalidator` ignore the lockout. A locked account, a wrong password and an unknown user name give the same 401 problem, whose text says that repeated attempts are blocked for a while. The per-address rate limit stays.

## D3 Sandbox clone, trusted collection
The repository's `.git` is never mounted. Per session the host creates a standalone clone (`git clone --no-local`, single branch, no remote left, so no credentials either) and mounts only that directory. Afterwards the host never runs git with the clone as its repository. It collects the result with the trusted repository's git directory, the clone's directory as work tree and a temporary index: `read-tree <base>`, `add -A`, `write-tree`, `commit-tree`, `update-ref`. Every host git call also sets `core.hooksPath=/dev/null` and `core.fsmonitor=false`, and ignores submodules, because git starts processes in nested repositories. Nested repositories in the result are left out and named in the notes.

Trade-off: commits the agent made itself become one commit. Alternative: fetch from the clone; rejected, because it makes the host's git read a repository the sandbox controls.

The container runs with `--cap-drop ALL`, `--security-opt no-new-privileges`, and memory and process limits from new options with defaults. Its error output is always read, so a full pipe cannot block it. No new interfaces; `IWorktrees` and `ISandboxRuntime` keep one implementation each.

## D4 MCP
Error results of a tool with untrusted output get the same wrapping and taint as normal results, protocol errors included. The decision request gets an optional `fingerprint`; when it differs from the stored one the answer is 409 `mcp.tool_changed`. The web UI always sends it. Before a frozen call runs, the guard checks that the tool is still approved with the definition it had when it was frozen.

## D5 RSS addresses
The check is in the HTTP handler's connect step, on the resolved address, so it also covers redirects and DNS rebinding: the connection goes to the address that was checked. Refused: loopback, private, link-local, unique local, carrier-grade NAT, multicast, unspecified, and IPv4-mapped forms of these. Only the article fetcher uses it, not the FreshRSS client.

## D6 Recurring tasks
A failed run (budget included) of a `cron` task or a repeating `event` task goes to `waiting` for the next occurrence with the failure kept as its status reason. The owner gets one `normal` notification for the first failure after a success, not for every one. Other tasks end `failed` as before.

The kill switch cancels running and pending one-time tasks. Recurring tasks and tasks with a future start keep their trigger: a running one is stopped and waits for its next occurrence. While the switch is active nothing starts, as before.

## D7 Approvals
Once a decision is stored, execution and resuming use the application's lifetime, not the request's. An exception becomes a `failed` payload with a safe message. After a crash in between, a start-up pass resumes tasks whose decided action never resumed them, saying the result is unknown; the action is never repeated. The frozen call runs with the tool policy of the task that asked.

## D8 Web UI
- A running chat turn belongs to an app-level store, not to the view. Leaving the page does not abort it; Stop does. Drafts are kept per conversation in `sessionStorage` and cleared on logout.
- One guard composable covers in-app navigation and closing the tab, used by the config editor, chunk editor and preferences.
- The chat reserves the height of the composer and the confirm bar, and follows new text only while the user is at the end.
- Prices have no currency in Marshal's configuration, so the cost view says that amounts use the unit of the configured prices instead of inventing a symbol.
- No visual redesign: only existing components and tokens.
