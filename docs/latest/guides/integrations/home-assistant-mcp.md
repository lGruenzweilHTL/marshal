---
icon: fa-solid fa-house-signal
description: "Let the model control your home through Home Assistant's MCP server, with Marshal's risk rules deciding which calls need confirmation."
---

# Home Assistant MCP server

Let the model control your home through Home Assistant's MCP server, with Marshal's risk rules deciding which calls need confirmation.

Marshal uses HA's REST and websocket APIs for its own system calls and HA's MCP server for model-driven home control. The MCP server is configured as server id `ha`.

## Before you start

- [Home Assistant is connected](home-assistant.md) with `ha.url` and `ha.tokenSecret`.
- In HA, the **Model Context Protocol Server** integration is installed. Marshal uses its address `/api/mcp/assist`, which serves only the Assist API for the entities you exposed. Tool names can vary with the HA version, so check what your HA reports.
- The entities Marshal may control are exposed to Assist. HA's exposure settings are the first filter.

## Steps

::: steps
1. **Add the server file**

   Create `/config/mcp/ha.yaml`, or copy `deploy/config.example/mcp/ha.yaml`:

   ```yaml [/config/mcp/ha.yaml]
   id: ha
   transport: http
   url: http://homeassistant.local:8123/api/mcp/assist
   authTokenSecret: ha_token
   untrusted: false
   untrustedTools: ["todo__get_items"]
   ```

   `authTokenSecret` is a secret name. It may be the same secret as `ha.tokenSecret`. Marshal sends it as a bearer token. See [MCP servers](../../configuration/mcp-servers.md) for every key.

   MCP files are hot-reloaded. No restart is needed. The new tools appear in the next turn.

2. **Keep the shipped risk rules**

   `deploy/config.example/risk.yaml` contains:

   ```yaml [deploy/config.example/risk.yaml]
   risk:
     - match: { tool: "ha.*", domain: [lock, alarm_control_panel] }
       tier: confirm
     - match: { tool: "ha.*", domain: cover, deviceClass: [garage, door, gate] }
       tier: confirm
     - match: { tool: "ha.*" }
       tier: safe
   ```

   Rules are evaluated in order and the first match wins. Marshal resolves the call's targets first, so `ha.intent__HassTurnOff` with `area = hall` is checked against every light and lock in the hall. A lock in the hall makes the whole call `confirm`.

   > [!IMPORTANT]
   > External tools that no rule matches default to `confirm`. Without the catch-all `ha.*` rule every HA call would ask for confirmation. Keep a safe rule for the calls you trust.

   See [risk rules](../risk-rules.md).

3. **Mark third-party text as untrusted**

   To-do lists synced from other apps hold text other people typed. Mark only the list read tool:

   ```yaml
   untrustedTools: ["todo__get_items"]
   ```

   Reading a list then taints the run (source `mcp:ha`), while home control stays trusted. In such a run Marshal asks before it switches anything, whatever your rules say. Home Assistant 2026.10 and newer mark their read tools as read-only, so state lookups still run; with 2026.9 they ask too. See [actions on devices](../../concepts/untrusted-content.md#actions-on-devices). `untrustedTools` takes globs on the tool name HA reports. A glob that matches no tool shows a warning on `/health` and the config view. You cannot combine `untrusted: true` with `untrustedTools`: Marshal rejects the file. See [untrusted content](../../concepts/untrusted-content.md).

4. **Decide on tool pinning**

   Marshal pins each HA tool's definition at first discovery. HA's tool list changes when you expose entities or add intents, and every new or changed tool then waits for your approval under System > Configuration before the model sees it. If that is too much noise, turn pinning off for this server:

   ```yaml
   pinTools: false
   ```

   Pinning catches a tool definition that changes after you set Marshal up; it does not judge the first definitions. See [tool pinning](../../configuration/mcp-servers.md#tool-pinning).
:::

## What the model can reach

Marshal connects to `/api/mcp/assist`. Through it the model sees only the entities and scripts you exposed to Assist.

The main address `/api/mcp` can offer more. Home Assistant 2026.12 creates the integration as "All LLM APIs", and `/api/mcp` then lists administrative tools too, such as `homeassistant__call_action` (any action on any entity, exposed or not), `config__*` (change settings, remove entities, areas and devices) and tools for automations, scripts and repairs. With an administrator token the model could unlock a lock that you did not expose. Keep the address ending in `/assist`.

Marshal protects the calls in two ways, whichever address you use:

- A call that addresses something with `entity_id`, `device_id`, `area_id`, `floor_id`, `label_id`, `target`, `action` or `service` is `confirm` (reason `unresolved_target`), because Marshal cannot tell what it acts on.
- Through the main address, only `intent__*` tools get their `name`, `area`, `floor` and `domain` arguments resolved to exposed entities. Any other tool with such arguments (`config__*`, `automation__*`, ...) is `confirm`, because the words may name something else than an entity. A call without any target is `confirm` too, unless the tool only reads (`homeassistant__GetLiveContext`, `llm__GetDateTime`, `todo__get_items`). Through `/api/mcp/assist` such calls keep the tier of your rules, so an exposed script runs without asking.

If your Home Assistant answers 404 on `/api/mcp/assist` (older than 2026.9), Marshal connects to `/api/mcp` and shows the health warning `ha.mcp_not_exposed_only`. Update Home Assistant; the warning disappears at the next reconnect. The update to 0.3.0 changes a configured `/api/mcp` to `/api/mcp/assist` in `config/mcp/*.yaml` (`marshal migrate-config`), only for the server with `id: ha` or one that has the same scheme, host and port as `ha.url` in `marshal.yaml`. Other products that use the same path stay as they are. Marshal checks and switches the address only for the server `ha`.

## Tool names

Tools use the server id as namespace, without an `mcp.` prefix.

| HA reports | Internal id | Model-facing name |
|---|---|---|
| `intent__HassTurnOn` | `ha.intent__HassTurnOn` | `ha_intent__HassTurnOn` |
| `homeassistant__GetLiveContext` | `ha.homeassistant__GetLiveContext` | `ha_homeassistant__GetLiveContext` |

Characters outside `[a-zA-Z0-9_-]` become `_`. Names over 64 characters are shortened with a hash suffix. Risk rules match the internal id.

## Limits

- The server id and `toolPrefix` must match `[a-z][a-z0-9]*`. `home_assistant` is rejected.
- Reserved built-in namespaces (`mail`, `music`, `timers` and others) cannot be used as id or `toolPrefix`.
- A server that is down loses its tools until it reconnects (with backoff). Other tools keep working and `/health` shows a warning.
- A bad file is rejected on its own. Other servers load.
- A tool list never changes in the middle of a turn.
- Tools the voice satellite denies (`denyTools`, `denyConfirm`) are hidden, not refused. See [satellites](../voice/satellites.md).

## Check that it works

1. Open `/health`. Server `ha` shows no warning.
2. Ask "turn on the kitchen light". The light switches on without a confirmation, as the catch-all rule says.
3. Ask "unlock the front door". Marshal asks for confirmation first.

## Troubleshooting

- **No `ha_` tools.** Check the URL ends in `/api/mcp/assist`, the MCP Server integration is installed, and the token is valid.
- **Warning `ha.mcp_not_exposed_only`.** Your Home Assistant does not know the address. See [what the model can reach](#what-the-model-can-reach).
- **Every call asks for confirmation.** The catch-all `ha.*` rule is missing from `risk.yaml`.
- **Warning for a glob.** The tool name HA reports differs. Read the exact name on the config view.

## Related

::: cards
- [Connect Home Assistant](home-assistant.md)
- [Custom MCP servers](custom-mcp-servers.md)
- [MCP servers reference](../../configuration/mcp-servers.md)
- [Risk rules](../risk-rules.md)
- [Tool visibility](../../concepts/tool-visibility.md)
:::
