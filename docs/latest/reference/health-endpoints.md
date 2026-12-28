---
icon: fa-solid fa-heart-pulse
description: "The unversioned endpoints of Marshal and of the executor host that report health and supported versions."
---

# Health and discovery endpoints

The unversioned endpoints of Marshal and of the executor host that report health and supported versions.

## Marshal

### `GET /health`

Liveness and readiness. No authentication. The response carries the overall status only, with no check names, descriptions or warnings, so it reveals nothing about your configuration. Use it for container health checks and uptime monitors. For details, read the warnings of [`GET /api/v1/system/health`](#get-apiv1systemhealth) as a signed-in user.

```sh
curl -s http://<marshal>:8080/health
```

| HTTP status | Body | Meaning |
|---|---|---|
| `200` | `{"status":"healthy"}` | All checks are healthy. |
| `200` | `{"status":"degraded"}` | At least one check has warnings. Marshal still serves requests. |
| `503` | `{"status":"unhealthy"}` | At least one check failed. |

The HTTP status codes are the same as in earlier versions, so health checks that only look at the status keep working. Earlier versions also returned a `checks` object; it is gone. Monitors that parsed it should read `/api/v1/system/health` instead.

### Checks

Marshal runs these checks and folds them into the overall status. Their findings appear as warnings (with a `component`, a code and a message) in `GET /api/v1/system/health`.

| Check | Healthy | Degraded or unhealthy |
|---|---|---|
| `database` | The database answers. | `unhealthy`: unreachable. |
| `config` | Configuration files are loaded. | `degraded`: a file failed to reload (the previous version stays active), or a skill or template was rejected. |
| `secrets` | Every referenced secret resolves. | `degraded`: an optional secret reference does not resolve (the warning names the reference, never a value). A secret that startup requires (model API keys, OIDC client secret, the Home Assistant token) fails startup instead. |
| `mcp` | Every MCP server is connected. | `degraded`: a server is down or connecting, an `untrustedTools` glob matches no tool, or a file in `/config/mcp` is rejected. A down server's tools are hidden while other tools keep working. |
| `memory` | The `sqlite-vec` extension loads. | `unhealthy`: it does not load. Vector search fails until it does. |
| `tools` | Every name in `tools.core` is known. | `degraded`: `tools.core` names an unknown namespace. |
| `homeassistant` | Not configured, or connected. | `degraded`: `ha.url` is set and there is no connection. |

> [!NOTE]
> The web UI shows the warnings on the **System** page and moves the health widget up on **Home** when the status is not healthy. If it cannot read the warnings, it shows the overall status only.

### `GET /api/versions`

Lists the API versions this build serves. No authentication. The Home Assistant component calls it during setup.

```json
{ "supported": ["1.0"], "deprecated": [] }
```

A request to an unknown `/api/...` route or an unsupported version returns `404` with the problem code `api.unsupported_version`, the header `api-supported-versions` and the list `supportedVersions`.

### `GET /api/v1/system`

Requires authentication. Returns the application `version`, `supportedApiVersions`, `deprecatedApiVersions`, `eventSources` and `simulatedIntegrations`. `eventSources` lists, for each event source, its `source` name, `connected` state, whether it is a `webhook` source and `lastReceivedAt`. For webhook sources, `connected` means a webhook arrived in the last 24 hours. See [events](events.md). `simulatedIntegrations` lists the integrations [demo mode](../guides/demo-mode.md) simulates (`home_assistant`, `printers`, `mail`, `rss`, `notes`, `web`); it is empty without demo mode.

### `GET /api/v1/system/health`

Requires a signed-in user or a token with the `admin` scope. Returns `warnings`: the current health warnings, errors first, then by component and code. The list is empty when everything is fine. Changes are published on the live topic `health` (event `health.changed`, see [live events](../api/live-events.md)). The anonymous `/health` returns only the overall status.

#### Health warnings

Each warning has a `component` (for example `database`, `mcp:paperless`), a stable `code`, a `severity` (`warning` or `error`), a `message` in German and English, an optional `link` into the web UI and `since`, when it first appeared. Messages are written by Marshal and never contain secret values or text from external systems; error details stay in the log and the config view.

| Code | Severity | Meaning |
|---|---|---|
| `database.unreachable` | error | The database does not answer. |
| `memory.vector_search_unavailable` | error | Memory vector search is unavailable. |
| `secrets.missing` | warning | A secret that `/config` references does not resolve. |
| `config.reload_failed` | warning | A file in `/config` failed to reload; the previous version stays active. |
| `config.skill_rejected` | warning | A skill was rejected. |
| `config.template_rejected` | warning | A template was rejected. |
| `homeassistant.disconnected` | warning | The Home Assistant websocket is disconnected. |
| `mcp.unreachable` | warning | An MCP server is down; its tools are hidden. |
| `mcp.config_rejected` | warning | An MCP server file was rejected. |
| `mcp.untrusted_tools_unmatched` | warning | An `untrustedTools` glob matches no tool of the server. |
| `mcp.tool_pending` | warning | A tool of an MCP server waits for approval ([tool pinning](../configuration/mcp-servers.md#tool-pinning)). |
| `plugin.pending` | warning | A plugin is new or changed and waits for [approval](../guides/integrations/plugins.md#approve-a-plugin). |
| `plugin.invalid` | warning | A plugin has errors and is inactive. |
| `plugin.tools_rejected` | warning | The tools of an active plugin are missing, because another source, such as an MCP server with the same id, already uses the name. |
| `model.unreachable` | warning | The provider of a configured model or of the embedding model does not answer. The component is `model:<key>` (`model:embedding` for the embedding model). |
| `model.unauthorized` | warning | The provider refuses the API key of a model. |
| `model.missing` | warning | The provider answers but does not have the model. For Ollama the message names the `ollama pull` command. |
| `tools.unknown_core_namespace` | warning | `tools.core` names a namespace no tool source has. |
| `http.forwarded_headers_unconfigured` | warning | `http.trustForwardedHeaders` is on and a request carried `X-Forwarded-*` headers from an untrusted peer, so they were ignored. The message names every such peer address (at most 8, never the header values), also when `http.trustedProxies` or a `serverDomain` is set, because then the entry is wrong. The log has one line per new address. The same address in `http.trustedProxies` fixes it ([reverse proxy](../installation/reverse-proxy.md#trust-the-proxy)). |
| `ha.mcp_not_exposed_only` | warning | Your Home Assistant does not offer the MCP address for exposed entities only (`/api/mcp/assist`). Marshal uses the main address and asks for confirmation when a call has no recognizable target. Update Home Assistant ([Home Assistant MCP server](../guides/integrations/home-assistant-mcp.md#what-the-model-can-reach)). |

The `model.*` warnings come from a listing request to each model provider about every five minutes: Ollama's model list, an OpenAI-compatible server's `/models` and, for Claude, one model lookup. These are metadata reads: no completion or embedding call is made and nothing is billed. A warning goes away by itself within about five minutes after the provider works again. An OpenAI-compatible server without a model listing raises no `model.missing`. [`marshal check`](cli.md#marshal-check) makes a real call instead.

The web UI shows the warnings in a banner on every page, and the model can read them with `system.health` (see [tools](tools.md)). You can dismiss the banner; it returns when the set of warnings changes, also when a warning that was resolved appears again. On phones it takes one line.

### Other unversioned paths

`/openapi/{document}.json`, authentication callbacks and the web UI routes are unversioned too. See [OpenAPI](../api/openapi.md).

## Executor host

The separate [executor host](../installation/executor-host.md) answers `GET /health` without authentication.

```json
{ "status": "ok" }
```

## Related

::: cards
- [Observability guide](../guides/observability.md)
- [Metrics and traces](metrics-and-traces.md)
- [API overview](../api/index.md)
- [Troubleshooting](../guides/troubleshooting.md)
:::
