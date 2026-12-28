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
| `marshal init` | Sets up an installation folder with a wizard. |
| `marshal backup` | Writes a backup now, next to the nightly ones. |
| `marshal check` | Calls every configured service once and reports what does not work. |
| `marshal migrate-config` | Applies the config changes a release needs. |
| `marshal tokens <command>` | Manages API tokens without a web login. |
| `marshal tls export` | Prints the root certificate of Marshal's own HTTPS certificate. |
| `marshal setup-code` | Creates the one-time code that claims the admin account. |
| `marshal demo <command>` | Removes or seeds the demo data. |
| `marshal plugins validate <dir>` | Checks a plugin folder. |
| `marshal --export-openapi <file>` | Writes the OpenAPI document and exits. |
| `marshal --export-openapi-dir <dir>` | Writes the OpenAPI document of every supported API version and exits. |
| `marshal --print-api-version` | Prints the newest API version and exits. |

Any other arguments go to the ASP.NET Core host as configuration arguments. Marshal does not define further flags.

## `marshal init`

```sh
marshal init [--out <dir>] [--force] [--host-uid <uid>] [--host-gid <gid>] [--from-installer] [--result <file>]
marshal init --upgrade [--out <dir>] [--host-uid <uid>] [--host-gid <gid>] [--result <file>]
marshal init --non-interactive [--out <dir>] [--answers <file.yaml>] [--<answer> <value>]... [--secret <name>=@<file>|-]...
```

Sets up an installation: it asks a few questions and writes `compose.yaml`, `config/`, `secrets/` and `update.sh` into `--out` (default: the current folder). It needs no configuration, database or network, and it runs in a one-shot container with only that folder mounted, never inside a running instance:

```sh
docker run --rm -it --user 0 -v "$PWD/marshal:/out" ghcr.io/lgruenzweilhtl/marshal:latest init --out /out --host-uid "$(id -u)"
```

`--user 0` lets the wizard give the secret files to the user Marshal runs as in the image (see below). Without it the wizard still works, but the secret files stay with the caller, and it prints the `chown` command to run.

### Questions

The wizard asks in this order, and every question has a default. An answer is checked when you give it, and the wizard asks again when it is not valid. The name in the first column is the key of the answers file and the option for `--non-interactive`.

| Answer | Asked | Default | Notes |
|---|---|---|---|
| `language` | always | `en` | `en` or `de`; the language of the owner. |
| `provider` | always | `ollama` | `ollama`, `anthropic` or `openai-compatible` (llama.cpp, vLLM, LM Studio). |
| `modelEndpoint` | not for `anthropic` | `http://ollama:11434` for Ollama | The model server's URL. With the Ollama default the written `compose.yaml` also starts an Ollama container. Required for `openai-compatible`. |
| `fastModel`, `standardModel` | always | `qwen3:8b`, `qwen3:30b` (Anthropic: `claude-haiku-5-5`, `claude-sonnet-5-5`) | Model names for the fast and the standard tier. Models the server lists are offered as choices; any other name stays possible. Without a GPU the wizard warns that local models are slow and shows the download size, and you can continue or go back. Known Claude models get `vision: true` and their price. |
| `embeddingSource` | not for `ollama` | `same` (OpenAI-compatible), `bundled` (Anthropic) | Where the memory model runs: `same` (the chat server), `bundled` (the Ollama of this install) or `other`. Anthropic has no embeddings, so it offers `bundled` and `other` only. |
| `embeddingProvider`, `embeddingEndpoint` | `other` | `ollama`, none | The kind and URL of the other embedding server. An OpenAI-compatible one can have its own key (`embedding_key`). `--embedding-endpoint` alone still means `other`. |
| `embeddingModel` | always | `bge-m3` | A multilingual embedding model. |
| `haUrl` | always | none (skipped) | The Home Assistant URL. |
| `reach` | always | `lan` | How you open Marshal: `lan` (Marshal serves HTTPS itself with its own certificate), `domain` (adds Caddy with a public certificate) or `proxy` (your existing reverse proxy). Always sets `notifications.publicUrl`. |
| `hostAddress`, `httpsPort` | `lan` | detected address, first free port from `8443` | The address in the certificate and the HTTPS port on the host. Port `8080` stays published in every way. |
| `httpPort` | port `8080` is in use on the host | first free port from `8080` | The host port of the plain HTTP address for Home Assistant and other clients with a token. The container's port stays `8080`. |
| `publicDomain` | `domain`, `proxy` | none | The domain (for `proxy` also a full `https://` URL with a path). Sets the passkey domain for the local login when it is a real name. |
| `proxyLocation` | `proxy` | `host` | Where the proxy runs: `host`, `container` or `machine`. Marshal trusts only the address that follows from it. |
| `proxyNetwork`, `proxySubnet` | `container` | none | The Docker network of the proxy and, if the installer does not know it, its subnet. |
| `proxyAddress` | `machine` | none | Addresses or CIDR networks of the proxy, separated by commas. |
| `configEditor` | always | `yes` | Whether admins can change the configuration in the web UI. Yes mounts `./config` writable and gives it to your primary group (`--host-gid`) with group write and setgid, and adds that group to the Marshal container; you stay the owner. No mounts it read-only. |
| `services` | always | none | A comma list of the services to connect: `printers`, `searxng`, `freshrss`, `caldav`, `notes`, `seerr`, `sonarr`, `radarr`, `jellyfin`, `github`, `proxmox`, `sso`, `mcp` (another MCP server) and `plugin` (the example plugin). `sso` needs `reach` `domain` or `proxy`. `sonarr`, `radarr` and `jellyfin` add `seerr`. Mail, music, displays, webhooks and the coding executor are set up after the installer. |
| `printerName`, `printerUrl` | with `printers` | none | One printer (interactively as many as you want). |
| `searxngUrl` | with `searxng` | none | The URL of your SearXNG. |
| `freshrssUrl`, `freshrssUser` | with `freshrss` | none | The URL and the user of FreshRSS. |
| `caldavAccount`, `caldavUrl`, `caldavUser` | with `caldav` | none | One CalDAV account (interactively as many as you want). |
| `notesRemote`, `notesBranch` | with `notes` | branch `main` | The git repository of the notes. |
| `seerrUrl`, `sonarrUrl`, `radarrUrl`, `jellyfinUrl` | with the service | none | The addresses of the media services. |
| `githubRepo`, `githubId` | with `github` | none | One repository as `owner/name` and the name the model uses for it (interactively as many as you want). |
| `proxmoxUrl`, `proxmoxTokenId`, `proxmoxFingerprint` | with `proxmox` | none | The https address, the token id (`user@realm!name`) and, for a self-signed certificate, its SHA-256 fingerprint. |
| `mcpId`, `mcpUrl`, `mcpDescription` | with `mcp` | none | One MCP server over HTTP (interactively as many as you want). The id is lowercase letters and digits, unique, and not `ha`. The server is written as `config/mcp/<id>.yaml` with `untrusted: true`. |
| `oidcAuthority`, `oidcClientId`, `oidcAdminGroup` | with `sso` | client id `marshal`, group `marshal-admins` | The issuer URL, the client id and the group whose members are administrators. Single sign-on is added next to the local login. |
| `demo` | always | `no` | Enables [demo mode](../guides/demo-mode.md). Home Assistant and the integrations can stay empty. |

Secrets are asked separately and typed hidden: `anthropic_key` (Anthropic API key, required with `anthropic`), `openai_key` (optional with `openai-compatible`), `embedding_key` (optional, for another OpenAI-compatible embedding server), `ha_token` (required when `haUrl` is set) and the secrets of the ticked services: `oidc_client`, `searxng_auth` (optional), `freshrss_api`, `moonraker_<printer>` (optional), `caldav_<account>`, `notes_token` (optional), `seerr_api_key`, `sonarr_api_key`, `radarr_api_key`, `github_pat` and `proxmox_token` and `mcp_<id>` (optional).

### Files

| File | Content |
|---|---|
| `compose.yaml` | Marshal pinned to the version of the image that ran the wizard, `./config` mounted writable (read-only when you turn the config editor off), the data volume, and the secrets as Docker secrets. An Ollama service when the endpoints point at `ollama`. |
| `config/` | The example configuration of the image with your answers filled in and its comments kept. It holds secret names only (for example `tokenSecret: ha_token`), never values. `config/mcp/ha.yaml` is written only when Home Assistant is set. |
| `secrets/<name>` | One file per secret, mode `600`, owned by the user Marshal runs as in the image. |
| `update.sh` | The update script of the same release, executable. |

Files owned by you: `config/`, `compose.yaml` and `update.sh` get the user id from `--host-uid`, so you can edit them. `--host-gid` is your primary group. With the config editor on, `config/` belongs to that group and `compose.yaml` adds it to the Marshal container (`group_add`), so a file that Marshal saves belongs to Marshal's user but to your group, and you can still edit it in place. An install as root has no group of its own and uses group `1654`. The wizard never overwrites an existing `compose.yaml`, `update.sh`, `config/marshal.yaml` or secret file unless you confirm that file (or pass `--force`); other existing example files are kept and listed. Whatever it replaces is copied to `backups/<date>-<time>/` first; if that copy fails, nothing is written.

When the files are written, the wizard validates them with the same rules Marshal applies at startup. An error is shown with the config key, for example `marshal.yaml: agent.maxSteps must be between 1 and 50.`, and the command exits with `1`.

### Running it again

In a folder with an install (a `compose.yaml` of Marshal and `config/marshal.yaml`) the wizard changes settings. It reads the install, so every question starts with the current value; a secret is kept without being shown, and typing a new one replaces it. The ports of the install itself are not "in use", and its pinned network subnet stays.

The installer and the install must have the same version. When they differ, the wizard changes nothing and exits with `1`: after a newer release, run `./update.sh` first; with an installer older than the install, use the installer of the matching version.

Before it writes anything, it copies `compose.yaml`, the Caddyfile and `config/` to `backups/<date>-<time>/`, the folder layout `update.sh` uses. It then changes only the keys of `config/marshal.yaml` whose value differs, so your comments and edits stay. In an MCP server file, too, a key changes only when your answer for it changed: a token name you wrote yourself stays.

`compose.yaml` is replaced only when it is still what Marshal wrote for the old answers. If you edited it, the file stays as it is, the new version goes to `compose.yaml.new`, and the wizard prints the lines that differ (`-` old, `+` new) so you can merge them. A change that does not touch `compose.yaml` leaves an edited file alone and writes no `compose.yaml.new`.

When nothing changes, the wizard says "Nothing changed" and writes no file and no backup. It does not say that the settings are changed when it could not apply an answer (an edited `compose.yaml`, a service it cannot remove): it lists them as "Not applied" and exits with `3`. Exit codes: `0` done, `1` failed, `2` usage error, `3` changed, but part of the answers was not applied.

### Non-interactive mode

`--non-interactive` asks nothing. Answers come from the options and from an answers file (a YAML mapping of answer to value; options win). Missing answers use the defaults. Answers without a default (an Anthropic key, the endpoint of an OpenAI-compatible server) are listed and the command exits with `1`, writing nothing.

```sh
marshal init --non-interactive --out /out --provider anthropic --ha-url http://homeassistant.local:8123 \
  --secret anthropic_key=@/run/keys/anthropic --secret ha_token=-  < ha-token.txt
```

Older scripts keep working: `--public-domain` without `--reach` means `--reach domain`, and with `--trusted-proxies` it means a proxy on another machine at those addresses. The install script also passes facts about the host (`--host-address`, `--host-name`, `--host-timezone`, `--gpu`, `--free-disk`, `--memory`, `--used-ports`, `--networks`, `--network-subnet`); each one is optional.

`--from-installer` says that `install.sh` started the wizard and does the rest (start, models, checks and the ending): the wizard then prints no next steps. `--result <file>` writes, after every successful run (also when a re-run changed nothing), what the script needs as `key=value` lines and never a secret: `changed` (`yes` or `no`), `reach`, `http_port`, `https_port`, `public_url`, `token_url`, one `link` per address to open, one `ollama_model` per model the Ollama of the install must have, and `todo` lines for services that need a step later. Neither option changes the files the wizard writes.

Secret values are never taken from options or the answers file: `--secret <name>=@<file>` reads a file, `--secret <name>=-` reads standard input (for one secret), and `--secret <name>=<value>` is refused.

### Upgrading an install

`marshal init --upgrade` is what [`update.sh`](../installation/upgrading.md) runs, in a one-shot container of the new image, after it changed the image line and before it restarts Marshal. It asks nothing and takes no answers. It moves `compose.yaml` (and the settings that belong to it) from the layout of an older release to the layout of this one, and it makes no backup: `update.sh` has copied `compose.yaml`, `config/` and the proxy files to `backups/` first.

- **A LAN install from 0.2.0** gets Marshal's own HTTPS: port `8443` is published, `http.localCertificate` covers the address of the host, its name and `localhost`, and `notifications.publicUrl` becomes `https://<address>:8443/`. Port `8080` stays. The config folder stays read-only.
- **An install behind a proxy** (a public URL on a domain, or trusted proxies) keeps `http.trustedProxies`, the public URL and the passkey name as they are and gets no HTTPS port.
- **An edited `compose.yaml`** is never overwritten. It keeps its content (`update.sh` has changed only the image line), the new layout goes to `compose.yaml.new` with the lines that differ, and `config/marshal.yaml` is left alone, so that no HTTPS link is promised that is not published. The message names the two keys to set after you merged the file.
- **A taken port 8443** does not stop the update: the new layout is written without HTTPS and the message says how to finish (free the port and run the installer of the new version in the folder, which asks for another port if you like).
- **Running it again** changes nothing. An install that already has the current layout, also one that went without HTTPS because the port was taken, is left as it is.

The header of the new `compose.yaml` names the release that wrote it, so a later `marshal init` reads the layout correctly and does not call the file edited. Exit codes: `0` upgraded or nothing to do, `1` failed (nothing is written), `2` usage error, `3` upgraded, but something is missing (the port is taken, `compose.yaml` was edited). `update.sh` goes on with `0` and `3`. `--result <file>` adds `layout` (`upgraded`, `current` or `edited`) and `https` (`on`, `port`, `edited` or `no`) to the lines described above, and the links only name HTTPS when it is set up.

### Look

On a terminal the wizard draws a gutter with a marker per question, collapses answered questions into one line and lets you pick choices with the arrow keys. It uses 24-bit colors when `COLORTERM` says `truecolor` or `24bit`, and 256 colors otherwise. With `NO_COLOR` set, or without a terminal, it prints the same lines as plain text with numbered choices and no escape codes.

### Exit codes

| Code | Meaning |
|---|---|
| `0` | The files are written and valid. |
| `1` | Answers are missing or invalid, or the result is not valid. |
| `2` | The arguments were wrong. |
| `130` | You cancelled the wizard; nothing was written. |

## `marshal backup`

```sh
marshal backup [--label <name>]
```

Writes the nightly backup (the `system-backup` task) now: an online copy of the database, the Data Protection keys, the local HTTPS certificate folder (if any) and the memory export of every owner, in `/data/backups/<yyyyMMdd-HHmmss>-<name>`. Without `--label` the name is `manual`. The command prints the folder as its last line. It works while Marshal runs and does not migrate or change the database.

```sh
docker compose exec marshal marshal backup --label before-experiment
```

The folder name does not match the dated pattern of the nightly backups, so the rotation (`maintenance.backupCopies`) never deletes it; delete it yourself when you no longer need it. A label holds letters, digits, `.`, `_` and `-` and starts with a letter or digit. [`update.sh`](../installation/upgrading.md) uses the label `pre-<version>`.

| Code | Meaning |
|---|---|
| `0` | The backup is written; the folder is on standard output. |
| `1` | The backup failed (an invalid label, a folder that exists already, a path that cannot be written). The reason goes to standard error. |
| `2` | The arguments were wrong. |

## `marshal check`

```bash
marshal check
```

Calls every configured service once and prints one line per check, with the fix when it fails:

```text
[ok]   model:fast: qwen3:4b answered.
[FAIL] ha: Home Assistant refused the credentials (ha.unauthorized). Fix: Check the API key, token or password secret and that its value is still valid.
[skip] mcp:files: The server is started as a program on demand; the check does not start it.
```

The command builds Marshal's services inside the running container; it does not start the web server, open a port or touch the database, so it is safe next to the running instance. Secrets resolve as at startup, and a required secret that is missing is a failed check of its own. A line never contains a secret or text of the external server, only what Marshal knows itself (a fix, an error code, the type of an exception).

What is checked:

- Every model: the provider's listing (reachable, key accepted, model present, as for the [`model.*` warnings](health-endpoints.md)), then one short real reply. The embedding model gets one embedding.
- When configured: Home Assistant, every MCP server with an HTTP address (it lists the tools; a server that Marshal starts as a program is skipped), every printer, SearXNG, FreshRSS, every CalDAV account, Seerr, Sonarr and Radarr, and GitHub (one allowlisted repository).
- Not checked, because Marshal has no cheap read-only call for them: Jellyfin (Marshal only builds links), mail accounts (set up per user in the web UI), Proxmox (a plugin, which reaches the API only inside its sandbox) and the notes remote.

A check gives up after two minutes; a model that is still loading may need a second run.

| Code | Meaning |
|---|---|
| `0` | Nothing failed. |
| `2` | At least one check failed. |

## `marshal migrate-config`

```sh
marshal migrate-config --from <version> --dir <config dir> [--host-uid <uid>]
```

Applies the config changes that a release needs to the files of an installation: every [config migration](../development/config-migrations.md) between `<version>` (the version the config was written for) and the version of the running image. It keeps comments and your other edits, lists each change, and checks the result with the same rules as startup and [`marshal init`](#marshal-init). It reads and writes files only: no database, no network. Files it changes go to `--host-uid`.

`update.sh` runs it in a one-shot container of the new image, as the user that owns the files:

```sh
docker run --rm --user 0 -v "$PWD:/out" ghcr.io/lgruenzweilhtl/marshal:<new version> migrate-config --from <old version> --dir /out/config --host-uid "$(id -u)"
```

The `secrets/` folder next to `--dir` is read for secret names only. If a migrated file would be invalid, the command prints each key and writes nothing. A second run changes nothing.

| Code | Meaning |
|---|---|
| `0` | Done, or no change was needed. |
| `1` | The migration or the check failed; nothing was written. |
| `2` | The arguments were wrong. |

## `marshal tls export`

```sh
marshal tls export > marshal-root.pem
```

Prints the root certificate (PEM) that signs the certificate of [`http.localCertificate`](../configuration/marshal-yaml/http.md), never a private key. Install it as a trusted certificate on a device to open Marshal there without a warning. The command reads the file in the data folder and works while Marshal runs. See [TLS and domains](../installation/tls-and-domains.md#marshals-own-certificate).

```sh
docker compose exec marshal marshal tls export > marshal-root.pem
```

| Code | Meaning |
|---|---|
| `0` | The certificate is on standard output. |
| `1` | There is no certificate yet (the feature is off or Marshal never started with it), or the file cannot be read. |
| `2` | The arguments were wrong. |

## `marshal setup-code`

```sh
marshal setup-code
```

Creates the one-time setup code that claims the admin account (the instance owner) with local credentials, and prints it once. The code has 10 characters from an alphabet without look-alikes. The setup page accepts it in any case, and spaces and dashes are ignored. A new call replaces the old code. Marshal stores only a hash and never logs the code; the startup log names this command while the admin account does not exist.

```text
Setup code for the admin account (it works once; a new call replaces it):
K7M2P9XQ4T
Open /setup in the browser and enter it there.
```

When the admin account exists, the command prints `The admin account already exists, so no setup code is needed.` and no code. Both cases exit with `0`; arguments print the usage and exit with `1`. The [installer](../installation/index.md) also prints a link that carries the code in the URL fragment (`/setup#code=...`), which browsers never send to a server. See [local accounts](../guides/authentication/local-accounts.md).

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
- [Quick start](../getting-started/quick-start.md)
- [Machine tokens](../guides/authentication/machine-tokens.md)
- [Demo mode](../guides/demo-mode.md)
- [API authentication](../api/authentication.md)
- [Data directory](data-directory.md)
:::
