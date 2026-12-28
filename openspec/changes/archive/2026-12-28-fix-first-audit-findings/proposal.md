## Why

A code audit of 0.3.0 found six defects that lose a setting, widen a task's tools, stop the host, or lose a remembered fact. They are confirmed in the current code. Five are fixed before the next release; one is deferred (see Non-Goals).

## What Changes

- A rerun of the setup and `update.sh` change a key of an MCP server file only when the answer behind it changed, so a hand-written `authTokenSecret` stays.
- The tool policy of a task created by a confirm-tier `tasks.create` / `tasks.watch` is frozen with the action and used on execution; an action whose policy cannot be derived is refused.
- A model or HTTP timeout in background suggestion and skill work is logged and does not stop Marshal.
- Empty sections and entries in `risk.yaml`, `satellites.yaml` and `mcp/*.yaml` are read as empty or reported as errors, never as a crash.
- Writing a closed memory again reopens it, and no `supersedes` edge keeps replacing it.

## Non-Goals

- Deferred, audit finding 5 "A stated end without a start is always rejected": such a write stays rejected ("validTo must be after validFrom.") and changes nothing. Storing statements about the past is not part of this change.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `instance-setup`: what a rerun may change in an existing file.
- `task-system`: the confirmed tool policy is the one the task gets.
- `suggestions`: model failures do not stop Marshal.
- `configuration`: empty sections and entries in `/config` files.
- `memory-store`: reopening closed chunks.

## Impact

One new nullable column `pending_actions.tool_policy` (migration). No public API change.
