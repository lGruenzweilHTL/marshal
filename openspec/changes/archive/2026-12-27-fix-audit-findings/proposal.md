# Fix the findings of the 0.3.0 audit

## Why

An audit of 0.3.0 found security holes and places where the web UI loses work or misleads. The worst one is proven by a test: a token with only `conversation:write` can register a passkey and sign in as admin. A git hook written inside the coding sandbox can run on the executor host. A cron task that fails once never runs again, the kill switch ends schedules for good, and the chat hides the question it asks the user to confirm.

## What Changes

**Security**
- Passkeys can only be added, listed and removed in a signed-in browser session, never with a token.
- Too many wrong passwords block only the password, not passkeys or open sessions, and the answer no longer reveals which user names exist.
- Local return addresses with control characters are rejected.
- The coding sandbox gets its own clone. The host never runs git on files or configuration the sandbox could write, and the container has resource and privilege limits.
- Error text of untrusted MCP tools is wrapped and taints the run. An MCP approval names the definition that was reviewed, and a frozen call of a changed tool does not run.
- RSS full text never connects to private, loopback or link-local addresses.

**Tasks and approvals**
- Recurring tasks keep their schedule after a failed run, and the owner is told once.
- The kill switch pauses schedules instead of cancelling them.
- An approved action finishes when the browser disconnects, and a failing action still resumes its task.

**Web UI**
- Chat: the question stays visible, Stop and Copy, drafts survive navigation, replies continue in the background, no forced scrolling, Enter adds a line on touch devices.
- Unsaved changes are protected; Pin keeps edits; config section links work.
- The inbox updates live and counts input requests; lists keep loaded pages; Back restores the scroll position.
- The health banner is smaller on phones and returns when a dismissed problem comes back.
- Smaller fixes: cost range, phone layouts, names instead of ids, music volume, expired tokens, dialogs, inputs kept after a failed save, screenshot script, vulnerable development packages.

## Non-goals

- New features from the audit's idea list (browser push, conversation search, account page with password change and sessions, run now / pause for tasks, attachments).
- Findings of the earlier partial audit that were never checked.
- Several users on one instance.
- A new API version: every contract change is an addition to v1.

## Capabilities

### Modified Capabilities
- `human-auth`, `executors`, `mcp-client`, `approval-queue`, `task-system`, `rss`, `web-chat`, `config-editing`, `web-shell`, `background-views`

## Impact

`Marshal.Api`, `Marshal.Core`, `Marshal.Tasks`, `Marshal.Integrations.FreshRss`, `Marshal.ExecutorHost`, `web/`, OpenAPI document (additions), docs in English and German, changelog.
