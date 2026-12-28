---
icon: fa-solid fa-circle-up
order: 70
description: "Update Marshal to a newer version of the image."
---

# Upgrading

Update Marshal to a newer version of the published image with one command, `./update.sh`: it backs up, applies config changes, checks that the new version is healthy and rolls back when it is not.

> [!IMPORTANT]
> Coming from 0.2.0? Read [upgrading from 0.2.0 to 0.3.0](#upgrading-from-020-to-030): a new port, a setup code and a changed Home Assistant address.

## Before you start

- An installation made with [`install.sh`](docker-compose.md#install-script) or `marshal init`: a folder with `compose.yaml`, `config/` and `update.sh`, whose `marshal` image has a version tag such as `:0.2.0` (not `:latest`). Other setups use the [manual steps](#update-by-hand).
- Marshal running: the backup runs inside the container.
- `curl` and Docker with Compose on the host.
- The changelog of the version you move to ([CHANGELOG](https://github.com/lGruenzweilHTL/marshal/blob/master/CHANGELOG.md)). The script shows it too.

## Update with update.sh

In the install folder:

```sh
./update.sh
```

::: steps
1. **It picks the release.** It reads the version from the image tag of the `marshal` service in `compose.yaml` and takes the newest release with the same major version. `--to <version>` picks another release. A release with a higher major version needs `--major`; without it the script names it and updates within your major version. It says so and does nothing when you already run the newest release.
2. **It fetches the script of that release.** If the `update.sh` of the target release differs from the one you started, it continues with that one, so an older install still gets the steps the new release needs. Your own `update.sh` is replaced by the new one after a successful update.
3. **It shows the changelog** sections of every release in between and asks for confirmation. `--yes` skips the question.
4. **It pulls the new image and backs up.** A failed pull changes nothing. Then it runs [`marshal backup`](../reference/cli.md#marshal-backup) in the running container (`/data/backups/<stamp>-pre-<version>`) and copies `compose.yaml` and `config/` to `backups/<stamp>/` in the install folder. If the backup fails, the script stops with nothing changed.
5. **It migrates the config.** A one-shot container of the new image runs [`marshal migrate-config`](../reference/cli.md#marshal-migrate-config) on `config/`: renamed keys and other changes are applied, comments are kept, and the result is checked like at startup. Secret files in `secrets/` are never touched.
6. **It switches.** It changes only the image tag in `compose.yaml`, runs `docker compose up -d` and waits up to three minutes for `GET /health` to answer healthy.
7. **It reports** the new version and where the backups are.
:::

| Option | Effect |
|---|---|
| `--to <version>` | Update to this release. Updates only go forward. |
| `--major` | Allow a release with a higher major version. |
| `--yes` | Do not ask for confirmation. |
| `--rollback` | Go back to the files saved by the last update (see below). |

The script prints every Docker command before it runs it, and draws its output like the setup wizard (`NO_COLOR` turns the colors off).

### When the update fails

If the config migration, the pull, the start or the health check fails, or you press Ctrl+C after the first change, the script puts `compose.yaml` and `config/` back from `backups/<stamp>/`, starts the old version again and says what failed.

A new version can change the database before it fails: at start Marshal applies pending database migrations. If the log shows `Applied N pending database migrations`, the script prints the steps to restore the database from the backup it made before the switch. Restore it only if the old version does not run cleanly with the migrated database, because migrations only go forward. See [backups and restore](../guides/backups-and-restore.md).

To go back after a successful update, run `./update.sh --rollback`. It restores the files of the newest `backups/<stamp>/`, starts that version and prints the same database steps. Pick the backup folder `<stamp>-pre-<version>` in `/data/backups` for them.

## Update by hand

Use this when you do not have `update.sh` or build the image yourself. Make a backup first (`docker compose exec marshal marshal backup`).

In the folder with your compose file:

```sh
docker compose pull marshal
docker compose up -d
```

To move to a specific version, change the tag of the `marshal` image in the compose file (for example `ghcr.io/lgruenzweilhtl/marshal:0.2.0`) before you pull. Read the notes for the versions in between, and apply any config change they list yourself. If you build the image from a clone of the repository instead, run `git pull` and `docker compose up -d --build` in `deploy/`.

## What happens at start

If the database has pending EF Core migrations, Marshal first copies the database file to `/data/marshal.db.<yyyyMMddHHmmss>.bak` (after a WAL checkpoint), then applies the migrations. The log says `Copied database to ... before migrating` and `Applied N pending database migrations`. Migrations only move forward; there is no downgrade. Memory is re-embedded when you changed the embedding model.

The `marshal tokens` command runs the same migration step.

## Notes for specific versions

### Upgrading from 0.3.0 to 0.4.0

Run `./update.sh`. It needs no questions beyond the usual confirmation. Then check these:

- **Passkeys.** In 0.3.0 any API token could add one. Open the security page and remove every passkey you do not know.
- **Device actions.** After Marshal read untrusted content, such as a mail or a web page, [actions on devices ask first](../concepts/untrusted-content.md).
- **MCP approvals** that were waiting during the update must be asked for again.
- **Executor host.** Update it too. The sandbox now runs as the host's user, so the repositories and worktrees must belong to that user (uid 1654 in the image).

### Upgrading from 0.2.0 to 0.3.0

Run `./update.sh` in the install folder. It does everything below without further questions (only the usual "Update Marshal?" confirmation; `--yes` skips it). It backs up first, so you can [roll back](#when-the-update-fails).

**What changes for you**

- **The first admin account needs a setup code.** If you have created the account already, nothing changes: `update.sh` says "The admin account exists already" and prints no code. If you have not, it prints a code and a link that contains it. A new code: `docker compose exec marshal marshal setup-code`. Why: [security notes](../concepts/security-model.md#the-installer-and-the-first-login).
- **Port 8443 appears (LAN installs).** An install without a domain or proxy gets HTTPS from Marshal itself on `https://<address>:8443/`. Port 8080 stays, so Home Assistant keeps working without a change. Your browser warns about the certificate once per device ([TLS and domains](tls-and-domains.md#marshals-own-certificate)). Sign-in works only over HTTPS; over `http://...:8080` it was never possible.
- **Behind a domain or proxy nothing moves.** The trusted proxies, the public URL and the passkey name stay as they are. No HTTPS port is added.
- **Home Assistant's MCP address changes** from `/api/mcp` to `/api/mcp/assist` in `config/mcp/ha.yaml` (see below).
- **Models and replies.** Claude replies are no longer cut off at 1,024 tokens, and `contextLength` reaches Ollama.
- The config folder stays read-only. Run the installer again to [turn the config editor on](installer-questions.md#6-config-editor).

**An edited `compose.yaml` stays.** `update.sh` never overwrites it. It changes only the image line. The new layout is in `compose.yaml.new`, and `config/marshal.yaml` is left alone, so no HTTPS link is promised that is not published. To finish:

::: steps
1. **See the difference.** `diff compose.yaml compose.yaml.new`
2. **Merge what you need** (the `8443` port, the log settings) into `compose.yaml`.
3. **Set two keys** in `config/marshal.yaml`, which the update message names: `http.localCertificate` (`enabled: true`, the host's names and addresses, `port: 8443`) and `notifications.publicUrl` (`https://<address>:8443/`).
4. **Apply it:** `docker compose up -d`
:::

**Port 8443 is taken.** The update goes on. The new layout is written without HTTPS, and the message says so. Free the port, then run the installer of the new version in the folder: `curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/download/v<x.y.z>/install.sh | sh -s -- --dir <folder>`. It asks for another port if you like. Until then there is no way to sign in from a browser on a LAN install, so do this soon.

**Exit code `0` also with open problems.** After the new version is healthy, `update.sh` tests the links, runs [`marshal check`](../reference/cli.md#marshal-check) and prints what does not work yet, each with its fix. These are warnings: they never roll the update back, and the script still exits with `0`. Read the "Open problems" part of the summary. A typical entry is a model that Ollama has not downloaded yet.

**What a rollback restores.** `./update.sh --rollback` (and an automatic rollback after a failed update) puts back `compose.yaml`, `config/` and the proxy files from `backups/<stamp>/`, and removes only the files the update created. Files you added stay. It does **not** restore the database: 0.3.0 adds one column for the setup code, and 0.2.0 starts with it. If the old version does not run cleanly, the script prints the steps to restore the database from the backup it made before. The certificate folder `/data/tls` stays in the data volume.

**Home Assistant: only exposed entities.** In Home Assistant 2026.12 the MCP integration offers "All LLM APIs" at `/api/mcp`. With an administrator's token the model could then call any action on any entity, also entities you did not expose to Assist (a lock that was not exposed could be unlocked), and change settings. The migration moves a `/api/mcp` address of the server `ha` in `config/mcp/*.yaml` to `/api/mcp/assist`, which serves only the Assist tools for exposed entities and scripts. What changes:

- The model no longer sees tools such as `homeassistant__call_action`, `config__*` and `automation__*`. If you relied on them, they are gone on purpose.
- Entities you did not expose to Assist can no longer be controlled. Expose them in Home Assistant (Settings, Voice assistants, Expose) if you want them.
- Home Assistant older than 2026.9 has no such address. Marshal then uses `/api/mcp`, shows the health warning `ha.mcp_not_exposed_only` and asks for confirmation when a call has no recognizable target.

To go back on purpose, set `url` in `config/mcp/ha.yaml` to `http://<home assistant>:8123/api/mcp` and restart Marshal. Marshal keeps that address and shows no warning. Know the risk: the model sees the administrative tools of your Home Assistant, and a token of an administrator can use them. Marshal asks for confirmation for calls with a target it cannot resolve and for tools other than `intent__*` that take names, areas or domains, but a confirmed call runs with full rights. Prefer exposing the entities you need.

### After 0.1.0

- **Reverse proxy:** Marshal trusts forwarded headers only from loopback and from `http.trustedProxies`. A proxy on the Docker host (through the published port, so from the compose network's gateway), in a container or on another machine needs an entry before the upgrade, or login fails with `auth.https_required`. See [Trust the proxy](reverse-proxy.md#trust-the-proxy).
- **Monitoring:** anonymous `GET /health` returns only the status (same HTTP codes). Monitors that read checks or warnings from it read them, signed in, from `GET /api/v1/system/health`. See [health endpoints](../reference/health-endpoints.md).
- **Login:** local logins are rate limited per IP address and answer `429` when the limit applies.

## Roll back by hand

`./update.sh --rollback` does steps 1 and 2 for you.

1. Stop Marshal.
2. Set the previous image tag in the compose file (or check out the previous version of the repository and rebuild).
3. Replace `marshal.db` with the `.bak` file taken before the migration (or a backup from `/data/backups`).
4. Start Marshal.

## Check that it works

`docker compose logs marshal` shows a clean start, and `GET /health` is not `unhealthy`. After upgrading Marshal, update the Home Assistant integration from the same version. Its setup checks that Marshal supports API version 1.

## Related

::: cards
- [Backups and restore](../guides/backups-and-restore.md)
- [Config migrations](../development/config-migrations.md)
- [Database migrations](../development/database-migrations.md)
- [Supported versions](../reference/supported-versions.md)
:::
