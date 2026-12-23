---
icon: fa-solid fa-sliders
order: 20
description: "The integration is set up through a config flow with two fields and has reauthentication, reconfiguration, one option and diagnostics."
---

# Configure the Home Assistant component

The integration is set up through a config flow with two fields. It has a reauthentication step, a reconfigure step, one option and diagnostics.

## Config flow fields

| Field | Description |
|---|---|
| URL | Address of Marshal, for example `http://marshal.local:8080`. Must be `http://` or `https://`. Use the plain HTTP address on your network: the integration cannot accept a certificate that Home Assistant does not trust, such as Marshal's own. Include the path prefix if Marshal runs under one (`http.pathBase`). A trailing slash, query and fragment are dropped. |
| API token | A Marshal API token with the scope `conversation:write` (Assist), plus `aitasks:write` (AI Task entity) and the `stats:` scopes (sensors and calendar). The `home-assistant` preset selects all of them. Without `aitasks:write`, AI tasks fail; without a `stats:` scope, the matching sensors do not exist. |

Before it creates the entry, the flow checks, in order:

1. `GET /api/versions` lists API version `1.0`.
2. `GET /api/v1/me` accepts the token.

| Error shown | Cause |
|---|---|
| Enter a full http:// or https:// address | The URL is not an `http(s)` URL with a host. |
| Marshal is not reachable at this address | Connection failed or timed out (5 s connect, 10 s total for the checks). |
| Marshal does not support this integration's API version | `/api/versions` does not list `1.0`. |
| Marshal rejected the API token | Marshal answered `401` or `403`. |
| Unexpected answer from Marshal; see the log | Any other answer, for example a non-JSON response. |

The entry title is `Marshal (<host>)`. The URL is the entry's unique id: adding the same instance twice aborts with "This Marshal instance is already configured".

## Options

The integration has one option, set with **Configure** on the integration: the currency of the costs.

| Option | Description |
|---|---|
| Currency | A three-letter ISO 4217 code such as `EUR`. Marshal reports costs without a currency, so the cost sensors have no unit by default. With a currency they are monetary sensors in it; the values are not converted. Leave it empty for no unit. The entry reloads when you change it. |

Timeouts, tools, language and satellite behavior are configured in Marshal: [`agent`](../configuration/marshal-yaml/agent.md) and [`satellites.yaml`](../configuration/satellites-yaml.md).

## Change the URL or token

Use **Reconfigure** on the integration to change Marshal's address or token without removing it. The form asks for the address and an optional token; an empty token keeps the current one. The new values pass the same checks as the setup. When a check fails, the form shows the error and the old address stays in use. The new address must not belong to another Marshal entry. Entity ids and the assistant pipelines that use the agent stay as they are.

## Reauthentication

Home Assistant starts the reauthentication step, shown under **Settings > Devices & services**, when Marshal rejects the token of a conversation turn (`401` or `403`), of an AI task (`401` or `403`) or of a stats request (`401`). The agent also speaks its short error for the turn.

The step asks for the token only and checks it against `GET /api/v1/me`. It requires the scope `conversation:write`, and `aitasks:write` as well when a rejected AI task started it:

| Error shown | Cause |
|---|---|
| Marshal rejected the API token | Marshal answered `401` or `403`. |
| The API token lacks the scope `conversation:write` or `aitasks:write` | The token is valid but does not carry the scope the flow requires (the message names it). | |

Missing `stats:` scopes never start reauthentication. On success the entry keeps its URL and reloads with the new token. Revoke the old token with `marshal tokens revoke <token-id>` afterwards.

## Diagnostics

**Download diagnostics** on the integration gives a file with Marshal's version, the API versions it supports, the scopes of the token and the latest stats. The token and Marshal's address are redacted, also in the entry title and unique id.

## What the integration creates

One Marshal device with these entities, named after it:

- a conversation entity (`conversation.marshal`) for Assist, with German and English and streaming replies;
- an AI Task entity (`ai_task.marshal`) that generates data, with attachments, for automations. See [AI tasks](ai-tasks.md). It does not generate images;
- sensors, binary sensors and a schedule calendar for the stats the token may read. See [stats](stats.md).

## Related

::: cards
- [Installation](installation.md)
- [How it works](how-it-works.md)
- [Show Marshal's stats in Home Assistant](stats.md)
- [Run AI tasks from automations](ai-tasks.md)
- [Machine tokens](../guides/authentication/machine-tokens.md)
:::
