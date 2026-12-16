---
icon: fa-solid fa-key
description: "Create scoped, revocable tokens for machine clients such as the Home Assistant integration, scripts and webhook senders."
---

# Create and manage API tokens

Create scoped, revocable tokens for machine clients such as the Home Assistant integration, scripts and webhook senders.

## Before you start

- For the web UI route: sign in with a browser session. Token management is not available to token clients.
- For the CLI route: shell access to the Marshal container.

## Steps

### Create a token in the web UI

1. Open **Settings > Security**.
2. Under **API tokens**, choose to create a token. Enter a name (for example "Home Assistant"), the scopes and an optional expiry date.
3. Copy the token. Marshal shows it once and stores only its hash.

The form shows the scopes in groups. Each group has a checkbox that selects or clears all its scopes, and a mixed state when only some are selected. **Home Assistant** selects everything the Home Assistant integration uses; you can still clear single scopes.

You can grant only scopes you hold yourself. A `user` cannot create an `admin` token, and the form does not offer the `hooks` group to a `user`.

### Create a token with the CLI

The CLI works without a web login. Tokens belong to the instance owner.

```sh
docker compose exec marshal marshal tokens create --name home-assistant --scope home-assistant
docker compose exec marshal marshal tokens create --name ci --scope tasks:read --scope tasks:write --expires-in-days 90
docker compose exec marshal marshal tokens list
docker compose exec marshal marshal tokens revoke <token-id>
```

`--scope` also accepts the name of a [scope group or preset](#groups-and-presets). `create` prints the token once, with the individual scopes it holds, followed by "Store it now; it is not shown again." The service name in your compose file may differ. See the [CLI reference](../../reference/cli.md).

### Use the token

```http
POST /api/v1/conversation/turns HTTP/1.1
Authorization: Bearer <token>
```

See [API authentication](../../api/authentication.md).

### Revoke a token

In **Settings > Security** choose **Revoke** on the token, or run `marshal tokens revoke <token-id>`. The next request with that token gets 401. Revokes and creations are audited.

## Scopes

| Scope | Allows |
|---|---|
| `conversation:write` | `POST /api/v1/conversation/turns`. Needed by the Home Assistant integration. |
| `aitasks:write` | `POST /api/v1/ai-tasks`. Needed by the Home Assistant integration's AI Task entity. |
| `mcp:read` | Marshal's MCP server at `/mcp`: memory, notes and task read tools. See [MCP clients](../integrations/mcp-clients.md). |
| `mcp:write` | Marshal's MCP server: also `tasks_create` and `ask_marshal`. |
| `tasks:read` | Read tasks. |
| `tasks:write` | Create and change tasks. |
| `stats:cost` | The `cost` section of `GET /api/v1/stats`: cost today and this month, run counts and the median time to first reply. |
| `stats:attention` | The `attention` section of `GET /api/v1/stats`: counts of open approvals, input requests, suggestions and unread inbox items. |
| `stats:tasks` | The `tasks` section of `GET /api/v1/stats`: task counts, kill switch, health summary and version. Also the `health` live topic. |
| `stats:schedule` | `GET /api/v1/stats/schedule`: the upcoming runs of scheduled tasks. |
| `admin` | Admin endpoints and every live topic. |
| `hooks:uptime-kuma`, `hooks:proxmox`, `hooks:seerr` | Post webhooks of that source. Only `admin` users can grant them. See [webhooks](../../api/webhooks.md). |

A token with too few scopes gets 403. Revoked or expired tokens get 401.

The stats scopes return numbers, states and times only. They never return the text of a notification, approval, task or health warning. See [stats](../../api/stats.md).

### Groups and presets

Scopes are organized in groups. A group name stands for all its scopes when you create a token.

| Group | Scopes |
|---|---|
| `stats` | `stats:cost`, `stats:attention`, `stats:tasks`, `stats:schedule` |
| `tasks` | `tasks:read`, `tasks:write` |
| `mcp` | `mcp:read`, `mcp:write` |
| `hooks` | `hooks:uptime-kuma`, `hooks:proxmox`, `hooks:seerr` |

`conversation:write`, `aitasks:write` and `admin` belong to no group. The preset `home-assistant` selects `conversation:write`, `aitasks:write` and the `stats` group. No group or preset contains `admin`.

Marshal resolves a group or preset to individual scopes when it creates the token, and the token stores only those. A scope added to a group in a later version does not reach existing tokens. Your own scopes still limit what you can grant: a group or preset that contains a scope you do not hold is rejected.

`GET /api/v1/me/tokens/scopes` lists the standalone scopes, groups and presets you can grant. It lists only the scopes you hold, and leaves out a preset unless you hold all its scopes.

## Executor callback tokens

Tokens of kind `executor_callback` belong to coding sessions. They appear read-only in the list, cannot be created through the API or the UI and cannot be revoked there.

## Check that it works

```sh
curl -sS -H "Authorization: Bearer <token>" https://<marshal-host>/api/v1/me
```

> [!NOTE]
> `/api/v1/me` shows the principal's scopes. Token clients cannot reach endpoints reserved for browser sessions, such as token and secret management.

## Related

::: cards
- [Assist pipeline](../voice/assist-pipeline.md)
- [Webhooks](../../api/webhooks.md)
- [Stats](../../api/stats.md)
- [Secrets](../secrets.md)
:::
