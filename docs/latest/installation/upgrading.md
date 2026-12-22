---
icon: fa-solid fa-circle-up
order: 70
description: "Update Marshal to a newer version of the image."
---

# Upgrading

Update Marshal to a newer version of the published image with one command, `./update.sh`: it backs up, applies config changes, checks that the new version is healthy and rolls back when it is not.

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

### After 0.1.0

- **Reverse proxy:** Marshal trusts forwarded headers only from loopback and from `http.trustedProxies`. A proxy on the Docker host (through the published port, so from the compose network's gateway), in a container or on another machine needs an entry before the upgrade, or login fails with `auth.https_required`. See [Trust the proxy](reverse-proxy.md#trust-the-proxy).
- **Monitoring:** anonymous `GET /health` returns only the status (same HTTP codes). Monitors that read checks or warnings from it read them, signed in, from `GET /api/v1/system/health`. See [health endpoints](../reference/health-endpoints.md).
- **Login:** local logins are rate limited per IP address and answer `429` when the limit or an account lockout applies.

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
