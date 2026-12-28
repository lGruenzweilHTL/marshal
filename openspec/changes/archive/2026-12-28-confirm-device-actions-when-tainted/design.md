# Design

## Context

The guard and the visibility filter escalate on `ToolDescriptor.Persists` when `context.Taint.IsTainted`. Taint is per run, so a new turn starts clean. Home Assistant's MCP server sends a read-only hint per tool (read in its `dev` branch). No new interface and no new model-facing tool.

## Goals / Non-Goals

**Goals:** no device changes after reading outside text without the user's yes; no extra questions in untainted runs.

**Non-Goals:** see proposal.

## Decisions

- **New descriptor flag `Acts`**, separate from `Persists`, because event taint counts for one and not the other. Reusing `Persists` would break event automations.
- **One predicate** for "taint escalates this tool", used by both guard and visibility filter, so they cannot drift.
- **MCP: read-only hint, fail closed.** A name list for `ha` tools would age with every Home Assistant release. The hint is part of the pinned fingerprint, so a changed hint waits for approval. Hints of `untrusted` servers are ignored.
- **Built-ins:** `music.play`, `control`, `transfer`, `group`, `ungroup`; the timer tools that change a timer; `artifacts.show`.
- **Printer commands:** those with default tier `confirm` are marked too, so a risk rule cannot turn their confirmation off. `printer.pause` and `printer.emergency_stop` stay unmarked: the printer spec wants them to act at once.
- **Which Home Assistant sends the hint** (checked in its source, `components/mcp_server/server.py`): 2026.10.0 and newer send `readOnlyHint`, and `GetLiveContext` and `todo__get_items` are read-only. 2026.9.x, still the supported minimum, sends no annotations, so there every `ha` tool counts as acting.

## Risks / Trade-offs

- [A crafted event payload, e.g. a mail subject, can still switch devices] → accepted by the user; documented.
- [Home Assistant 2026.9.x sends no hints: state lookups ask too] → only in tainted runs; documented.
- [Lookups that taint a run also gate the action that follows in the same turn: `music.search` then `music.play`, `artifacts.list` then `artifacts.show`] → follows from the rule; documented.
- [One pending action per session: of several switches in one tainted turn only the last can be confirmed] → existing behavior for `persists` tools; documented.
- [In subagents and on satellites that deny confirmation, acting tools are hidden once tainted] → same rule as today for `persists`.
- [A server with `pinTools: false` can flip its hint] → that setting already trusts the server.

## Migration Plan

No data change. Changelog names the behavior change. Rollback is the previous image.
