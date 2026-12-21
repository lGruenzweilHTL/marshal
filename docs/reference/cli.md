---
icon: fa-solid fa-terminal
description: "Every command and flag of the marshal executable."
---

# Command line

Every command and flag of the `marshal` executable. The container ships `/app/marshal` and links it to `marshal` on the `PATH`, so you can run it inside the running container.

```sh
docker compose exec marshal marshal tokens list
```

With no arguments the executable starts the web server. The first argument selects a mode.

| Invocation | Mode |
|---|---|
| `marshal` | Starts the web server. |
| `marshal tokens <command>` | Manages API tokens without a web login. |
| `marshal demo <command>` | Removes or seeds the demo data. |
| `marshal plugins validate <dir>` | Checks a plugin folder. |
| `marshal --export-openapi <file>` | Writes the OpenAPI document and exits. |
| `marshal --export-openapi-dir <dir>` | Writes the OpenAPI document of every supported API version and exits. |
| `marshal --print-api-version` | Prints the newest API version and exits. |

Any other arguments go to the ASP.NET Core host as configuration arguments. Marshal does not define further flags.

## `marshal tokens`

Manages API tokens for machine clients. The commands read `/config/marshal.yaml` and the environment like the server does, open the database in `/data`, and create the database schema if it does not exist yet. Tokens belong to the instance owner. Each create and revoke is written to the audit log with actor kind `system` and actor `cli`.

> [!NOTE]
> Run these commands against the same `/config` and `/data` as the server. In the container they do this by default.

### `marshal tokens create`

Creates a token and prints its plaintext once.

```sh
marshal tokens create --name <name> --scope <scope|group|preset> [--scope ...] [--expires-in-days <days>]
```

| Flag | Required | Description |
|---|---|---|
| `--name <name>` | yes | A label for the token. |
| `--scope <name>` | yes, repeatable | A scope, a scope group or a preset to grant. At least one is required. |
| `--expires-in-days <days>` | no | Days until the token expires. A positive whole number. Without it the token does not expire. |

Known scopes:

| Scope | Allows |
|---|---|
| `conversation:write` | Send conversation requests (the Home Assistant component). |
| `tasks:read` | Read tasks. |
| `tasks:write` | Create and change tasks. |
| `stats:cost` | Read the cost section of `GET /api/v1/stats`. |
| `stats:attention` | Read the attention section of `GET /api/v1/stats`. |
| `stats:tasks` | Read the tasks section of `GET /api/v1/stats` and the `health` live topic. |
| `stats:schedule` | Read `GET /api/v1/stats/schedule`. |
| `admin` | Administrative endpoints. |
| `hooks:uptime-kuma` | Post Uptime Kuma webhooks. |
| `hooks:proxmox` | Post Proxmox VE webhooks. |
| `hooks:seerr` | Post Seerr webhooks. |

Groups and presets expand to their individual scopes before the token is created:

| Name | Kind | Scopes |
|---|---|---|
| `stats` | group | `stats:cost`, `stats:attention`, `stats:tasks`, `stats:schedule` |
| `tasks` | group | `tasks:read`, `tasks:write` |
| `mcp` | group | `mcp:read`, `mcp:write` |
| `hooks` | group | `hooks:uptime-kuma`, `hooks:proxmox`, `hooks:seerr` |
| `home-assistant` | preset | `conversation:write`, `aitasks:write` and the `stats` group |

The token stores and prints the individual scopes. No group or preset contains `admin`. An unknown scope fails with `token.invalid_scope` and the list of known scopes.

Output on success:

```text
Created token '<name>' (<token-id>) with scopes: <scopes>
<plaintext token>
Store it now; it is not shown again.
```

Marshal stores only a hash of the token. Use the plaintext in an `Authorization: Bearer <token>` header. See [API authentication](../api/authentication.md).

### `marshal tokens list`

```sh
marshal tokens list
```

Prints one line per token: id, name, scopes, creation time and a state, which is `active`, `expires <time>` or `revoked`.

### `marshal tokens revoke`

```sh
marshal tokens revoke <token-id>
```

Revokes a token by its id (from `marshal tokens list`). Prints `Revoked token <token-id>.`

### Exit codes

| Code | Meaning |
|---|---|
| `0` | Success. |
| `1` | The operation failed. The error message goes to standard error. |
| `2` | The arguments were wrong. The usage text goes to standard error. |

## `marshal demo`

Removes or seeds the sample data of [demo mode](../guides/demo-mode.md) for the instance owner. The commands read `/config` and the environment like the server does, build the server's services without starting it, and migrate the database if needed. Each command is written to the audit log with actor kind `system` and actor `demo`.

### `marshal demo reset`

```sh
marshal demo reset
```

Deletes exactly the rows the seeder recorded, with their run steps and memory edges. Rows that you or the agent created during the demo stay. A seeded conversation you continued stays too, because your turns refer to it. Works with demo mode on or off. Prints `Removed <count> seeded demo rows.`

A restart does not seed again after a reset. Use `marshal demo seed` for that.

### `marshal demo seed`

```sh
marshal demo seed
```

Seeds the sample data again, with times relative to now. Needs `demo.enabled: true` and no seeded data (run `marshal demo reset` first). Seeding memory needs the embedding model; when it cannot be reached, memory is skipped and the rest is seeded. Prints `Seeded <count> demo rows.`

The exit codes are the same as for `marshal tokens`.

## `marshal plugins validate`

```sh
marshal plugins validate <dir>
```

Checks a [plugin](../configuration/plugins-format.md) folder the same way Marshal does when it loads it. The command needs no configuration, database or network, and it does not run the plugin's code. The folder name must equal the plugin's `id`.

A valid plugin prints what it may do:

```text
sunshade 1.0.0 is valid.

Tools:
  sunshade.status  safe, trusted output, GET
  sunshade.set     confirm, untrusted output, GET POST, persists
Connections:
  api  URL set by the user, header Authorization
Settings:
  maxWind  default 40
```

An invalid plugin prints every error as `file:line:column: message` to standard error and exits with `1`. Wrong arguments exit with `2`.

## `marshal --export-openapi`

```sh
marshal --export-openapi <file>
```

Writes the v1 OpenAPI document to `<file>` without starting the server, and creates missing parent directories. The `servers` list is left out because the web UI calls the API on its own origin. The web build uses this to generate its API types (`npm run gen:api`). Without a file argument it prints a usage line and exits with `2`. See [OpenAPI](../api/openapi.md).

## `marshal --export-openapi-dir`

```sh
marshal --export-openapi-dir <dir>
```

Writes one `v<major>.json` per supported API version into `<dir>` (for example `v1.json`) and creates the directory if needed. Each file has the same content as `marshal --export-openapi` writes. The release checks use this to compare every published version with the last release. Without a directory argument it prints a usage line and exits with `2`.

## `marshal --print-api-version`

```sh
marshal --print-api-version
```

Prints the newest supported API version as `major.minor` (for example `1.0`) and exits with `0`. It starts nothing and reads no configuration. The release checks compare it with the docs version in `clay.yaml`.

## Environment

The CLI honors the same environment variables as the server, for example `MARSHAL__Paths__Config`, `MARSHAL__Paths__Data` and `MARSHAL__Paths__Secrets`. See [environment variables](../configuration/environment-variables.md).

## Related

::: cards
- [Machine tokens](../guides/authentication/machine-tokens.md)
- [Demo mode](../guides/demo-mode.md)
- [API authentication](../api/authentication.md)
- [Data directory](data-directory.md)
:::
