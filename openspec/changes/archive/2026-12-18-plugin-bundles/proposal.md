# Proposal

## Why

Every integration is compiled into Marshal today, so adding one means a pull request and a new image. Custom MCP
servers are the only way around that, and they are heavy for a few REST calls. A small, reviewable plugin format lets
the community extend an instance without trusting foreign .NET code, and it is the base for plugins the agent drafts
itself (a later change).

## What Changes

- **Plugin bundles.** A folder `/config/plugins/<id>/` holds `plugin.yaml` (what the plugin may do), `plugin.js` (what
  it does) and optional skills. The user's own values (URLs, secret names, settings) live in `/config/plugins.yaml`.
- **Approval.** A new or changed plugin does nothing until an admin approves its exact files in the web UI. The
  approval is stored in the database, so it works with a read-only `/config`.
- **Sandboxed JavaScript.** Tools run in an interpreter without file, process, .NET or network access. The only way out
  is an HTTP function that reaches the plugin's declared connections; Marshal adds the credentials, and scripts never
  see them.
- **Approved tiers count.** An approved plugin's declared tier is its default tier. `risk.yaml` still wins. MCP tools
  keep defaulting to `confirm`.
- **Proxmox becomes the first plugin.** The `infra.*` tools move from a .NET project into a plugin embedded in Marshal.
  The `proxmox` section of `marshal.yaml`, the tool ids, tiers and results stay the same.
- **`marshal plugins validate <dir>`** checks a plugin without running it, for authors and CI.
- **Author guide and templates** for both levels: a JavaScript plugin, and a container plugin (an MCP server in any
  language that the user runs and adds as today).

Nothing here is breaking.

## Non-goals

- No plugins written by the agent. That is the next change (`agent-authored-plugins`) and builds on this approval.
- No .NET assemblies as plugins, and no control of Docker by Marshal. Container plugins stay MCP servers the user runs.
- No install from a URL, no plugin index, no automatic updates.
- No webhooks, polling, background work, stored plugin data, custom UI or chat widgets in plugins. The Proxmox webhook
  normalizer stays built in.
- No migration of other integrations (GitHub, media) yet.
- No editing of plugin files in the web UI; only `plugins.yaml` is editable there.
- No change to branching, releases or docs versions.

## Capabilities

### New Capabilities
- `plugins`: the bundle format, user settings, approval, bundled plugins, the plugin view and API, and validation.
- `plugin-runtime`: how plugin scripts run: the sandbox, limits, HTTP access, credentials, results and errors.

### Modified Capabilities
- `tool-registry`: approved plugins as a tool source, their default tier, filler lines, and bundled plugins in reserved
  namespaces.
- `skills`: skills can also come from approved plugins.
- `config-view`: shows plugins; deciding plugin approvals is a second write action.
- `config-editing`: `plugins.yaml` is an editable file.

`proxmox` has no delta: its requirements stay as they are and are the acceptance criteria for the move.

## Impact

- **Code:** new project `Marshal.Plugins` (with tests); `Marshal.Integrations.Proxmox` is removed; changes in
  `Marshal.Core` (risk engine, registry, skill catalog, config file kinds), `Marshal.Data` (one table and migration),
  `Marshal.Api` (endpoints, CLI) and `web/` (plugin list and approval).
- **API:** new endpoints under `/api/v1/config/plugins`. Additive, so the API version stays 1.0.
- **Dependency:** `Jint` (JavaScript interpreter, BSD-2-Clause), only in `Marshal.Plugins`.
- **Docs:** new plugin pages (English and German), data model and package diagrams, package index, repository map.
- **`marshal-ha`:** not affected.
