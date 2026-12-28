---
icon: fa-solid fa-key
order: 10
description: "Marshal accepts two kinds of credentials: scoped API tokens for machine clients and a cookie session for people using the web interface."
---

# API authentication

Marshal accepts two kinds of credentials: scoped API tokens for machine clients and a cookie session for people using the web interface. This page describes both and lists the token scopes.

## Machine tokens

Send the token in the `Authorization` header:

```http
Authorization: Bearer <token>
```

A token has an owner, a name, a set of scopes, an optional expiry and a revocation time. Marshal stores only a hash of the token. The plaintext is shown once, at creation. A revoked, expired or unknown token gets `401`.

A token is authorized by its own scopes only. A token with `tasks:read` that calls an endpoint requiring `conversation:write` gets `403`.

### Scopes

| Scope | Allows |
|---|---|
| `conversation:write` | `POST /api/v1/conversation/turns` |
| `tasks:read` | Reading tasks |
| `tasks:write` | Changing tasks |
| `aitasks:write` | `POST /api/v1/ai-tasks` ([AI tasks](ai-tasks.md)) |
| `mcp:read` | Marshal's MCP server at `/mcp`, read tools ([MCP clients](../guides/integrations/mcp-clients.md)) |
| `mcp:write` | Marshal's MCP server, also `tasks_create` and `ask_marshal` |
| `stats:cost` | `GET /api/v1/stats`, section `cost` ([stats](stats.md)) |
| `stats:attention` | `GET /api/v1/stats`, section `attention` |
| `stats:tasks` | `GET /api/v1/stats`, section `tasks`; the `health` [live topic](live-events.md) |
| `stats:schedule` | `GET /api/v1/stats/schedule` |
| `admin` | Administrative endpoints and every [live topic](live-events.md) |
| `hooks:uptime-kuma` | Posting Uptime Kuma [webhooks](webhooks.md) |
| `hooks:proxmox` | Posting Proxmox VE webhooks |
| `hooks:seerr` | Posting Seerr webhooks |

Any valid token can call `GET /api/v1/me`. `GET /api/v1/events` needs a scope per topic (see [live events](live-events.md#topic-scopes)). Most other endpoints are for the web interface and need a cookie session; a token never reaches them regardless of its scopes. See [API overview](index.md#spa-internal-endpoints). Every operation in the [API v1 reference](v1/index.md) lists the credentials it accepts.

Scopes belong to groups (`stats`, `tasks`, `mcp`, `hooks`), and the preset `home-assistant` selects what the Home Assistant component uses. When you create a token, Marshal resolves a group or preset name to its individual scopes and stores only those, so a group that grows later never widens an existing token. See [machine tokens](../guides/authentication/machine-tokens.md#groups-and-presets).

Grant a token only the scopes its client needs. The Home Assistant component needs `conversation:write` for Assist and `aitasks:write` for its AI Task entity. For the sensors and the calendar it also needs the `stats:` scopes.

### Create a token

On the Marshal host, in the directory of your `docker-compose.yml`:

```sh
docker compose exec marshal marshal tokens create --name home-assistant --scope home-assistant
```

The command works without a web login, creates the token for the instance owner and prints the plaintext once. Repeat `--scope` for more scopes or group names, and add `--expires-in-days <days>` for an expiring token.

```sh
docker compose exec marshal marshal tokens list
docker compose exec marshal marshal tokens revoke <token-id>
```

In the web interface, open **Security** to list, create and revoke your own tokens. You can grant only scopes you hold yourself, so a user with the `user` role cannot create an `admin` token or a `hooks` token. Every create and revoke is recorded in the audit log with you as the actor.

Tokens of kind `executor_callback` belong to the coding executor. They show up read-only in the list and you cannot create or revoke them.

The full walkthrough is in [machine tokens](../guides/authentication/machine-tokens.md).

> [!IMPORTANT]
> Treat a token like a password. Store it in a secret store or environment variable of the client, never in a repository, and revoke it when the client is retired.

### Check a token

```sh
curl -H "Authorization: Bearer <token>" https://marshal.example.com/api/v1/me
```

Or run it here, with **Authorize** and your token (see [try the API from the docs](openapi.md#try-the-api-from-the-docs)):

::: request v1 GetMe
:::

```json
{ "id": "…", "displayName": "Lukas", "roles": [], "scopes": ["conversation:write"], "demo": { "enabled": false, "showBadge": true } }
```

`roles` is empty for token principals and `scopes` lists the token's own scopes.

## Cookie sessions (browser)

The web interface logs in through a backend-for-frontend (BFF) flow. For the `oidc` provider, Marshal is the confidential client (authorization code with PKCE) and keeps the identity provider's tokens on the server. The browser receives only a session cookie:

- `marshal_session`, `HttpOnly`, `Secure`, `SameSite=Lax`.

Login starts at `/api/v1/auth/login/{provider}` and ends at `/api/v1/auth/logout`. `GET /api/v1/auth/providers` lists the active providers without authentication. Set up providers in [OIDC](../guides/authentication/oidc.md) or [local accounts](../guides/authentication/local-accounts.md).

Browser sessions require HTTPS. A session request over plain HTTP fails with the problem code `auth.https_required`. Behind a TLS proxy, the proxy must send `X-Forwarded-Proto`, `http.trustForwardedHeaders` must stay on, and a proxy on another host or container must be listed in `http.trustedProxies` ([reverse proxy](../installation/reverse-proxy.md#trust-the-proxy)). Headers from any other sender are ignored.

### Sign-in limits and lockout

The `local` provider's sign-in, setup and passkey registration endpoints answer `429` with `auth.rate_limited` and a `Retry-After` header (seconds) when one client address sends more than `auth.loginAttemptsPerMinute` requests (default 10) in one minute to them.

Five wrong passwords lock the account's password for a while. The lockout applies to password sign-in only: passkeys still work and running sessions go on. A locked account, a wrong password and an unknown user name all answer `401` `auth.invalid_credentials` with the same text and cost about the same time.

### Passkeys

Adding, listing and removing passkeys needs a signed-in browser session. A token gets `403`, whatever its scopes.

| Endpoint | Purpose |
|---|---|
| `GET /api/v1/auth/local/passkeys` | The signed-in user's passkeys: `id`, `name`, `createdAt`. |
| `POST /api/v1/auth/local/passkeys/creation-options` | Options to create a passkey. |
| `POST /api/v1/auth/local/passkeys` | Stores the new passkey. |
| `DELETE /api/v1/auth/local/passkeys/{id}` | Removes one. `404` `auth.passkey_not_found`; `409` `auth.last_credential` when it is the only way to sign in (no password, no external login, no other passkey). |

A `returnUrl` must be a path on Marshal's origin. One with a scheme, a host, a backslash or a control character is refused.

### Session revalidation

Marshal checks a session cookie's user against the user store at most every 30 seconds: the user must exist and must have the same roles as the session. Otherwise the request fails with `401` and the session cookie is deleted. A demoted or deleted user therefore loses access within 30 seconds and signs in again. Bearer tokens are not affected.

### Antiforgery

Every state-changing request (anything except `GET`, `HEAD`, `OPTIONS`, `TRACE`) that is not bearer-authenticated needs an antiforgery token in the `X-XSRF-TOKEN` header. Fetch one from `GET /api/v1/auth/antiforgery` after every login and logout. A failed check returns `400` with one of these codes:

| Code | Cause |
|---|---|
| `auth.antiforgery_token_missing` | The request has no `X-XSRF-TOKEN` header. |
| `auth.antiforgery_cookie_insecure` | The header is there, but the antiforgery cookie is not, and the page's `Origin` or `Referer` is plain `http`. The browser dropped the `Secure` cookie. |
| `auth.antiforgery_cookie_missing` | The header is there, but the browser did not send the antiforgery cookie. |
| `auth.antiforgery_invalid` | Header and cookie are there, but the token does not match the session, for example after a sign-in or sign-out in another tab. |

Bearer requests skip this check, because a browser cannot attach a bearer token to a cross-site request. The exception is every state-changing request under `/api/v1/auth` (login, setup, passkeys, logout): it needs HTTPS and the token also when it carries an `Authorization` header, so a made-up header cannot switch the checks off.

### Roles and scopes

A cookie session carries the scopes of its roles. The same scope policies apply as for tokens.

| Role | Scopes |
|---|---|
| `user` | `conversation:write`, `tasks:read`, `tasks:write` |
| `admin` | all scopes, including `admin` and the `hooks:*` scopes |

A user with the `user` role who calls an endpoint that needs `admin` gets `403`.

## Related

::: cards
- [Machine tokens guide](../guides/authentication/machine-tokens.md)
- [Webhooks](webhooks.md)
- [Security model](../concepts/security-model.md)
:::
