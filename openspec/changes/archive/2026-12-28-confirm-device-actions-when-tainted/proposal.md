# Confirm device actions after untrusted content

## Why

In a tainted run only `persists` tools (memory and task writes) need confirmation. A mail or web page with hidden instructions can therefore make the model switch lights, sockets or heating, or start music, without asking. Risk rules such as `ha.*` → `safe` allow exactly that.

## What Changes

- Tools that act on devices are marked, and a call to one needs confirmation when the run read untrusted content. **BREAKING** behavior: such a command now asks first; a risk rule cannot turn this off.
- MCP tools count as acting unless the server marks them read-only and is not `untrusted`.
- Built-in music, timer and display tools are marked. Printer commands already need confirmation.
- Content of the event that started a run does not count for device actions, so event automations keep working. Memory and task writes are escalated as before.
- Untainted runs behave as before.

## Non-goals

- Treating `GetLiveContext` or other Home Assistant state reads as untrusted.
- Plugin tools: their authors already declare `persists` and a tier.
- Calendar writes and media requests (they need confirmation by default), notifications and mail drafts.
- A setting to turn the rule off.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `risk-guard`: taint escalation also covers tools that act on devices.
- `mcp-client`: which discovered tools count as acting.

## Impact

`Marshal.Abstractions` (tool descriptor), `Marshal.Core` (guard, visibility filter, MCP source), the music, timer and artifact tools, `Marshal.Demo` (simulated `ha.*` tools), docs in English and German, changelog. No API or data change. Ships in the same release as `fix-audit-findings`.
