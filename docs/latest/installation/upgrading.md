---
icon: fa-solid fa-circle-up
order: 70
description: "Update Marshal to a newer version of the image."
---

# Upgrading

Update Marshal to a newer version of the published image.

## Before you start

- A current backup of `/data` (`backups/` and `keys/` included). See [backups and restore](../guides/backups-and-restore.md).
- The changelog for the version you move to ([CHANGELOG](https://github.com/lGruenzweilHTL/marshal/blob/master/CHANGELOG.md)).

## Steps

In the folder with your `docker-compose.yml`:

```sh
docker compose pull marshal
docker compose up -d
```

To move to a specific version, change the tag of the `marshal` image in the compose file (for example `ghcr.io/lgruenzweilhtl/marshal:0.2.0`) before you pull. If you build the image from a clone of the repository instead, run `git pull` and `docker compose up -d --build` in `deploy/`.

## What happens at start

If the database has pending EF Core migrations, Marshal first copies the database file to `/data/marshal.db.<yyyyMMddHHmmss>.bak` (after a WAL checkpoint), then applies the migrations. The log says `Copied database to ... before migrating` and `Applied N pending database migrations`. Migrations only move forward; there is no downgrade. Memory is re-embedded when you changed the embedding model.

The `marshal tokens` command runs the same migration step.

## Notes for specific versions

### After 0.1.0

- **Reverse proxy:** Marshal trusts forwarded headers only from loopback and from `http.trustedProxies`. A proxy in another container or on another host needs an entry before the upgrade, or login fails with `auth.https_required`. See [Trust the proxy](reverse-proxy.md#trust-the-proxy).
- **Monitoring:** anonymous `GET /health` returns only the status (same HTTP codes). Monitors that read checks or warnings from it read them, signed in, from `GET /api/v1/system/health`. See [health endpoints](../reference/health-endpoints.md).
- **Login:** local logins are rate limited per IP address and answer `429` when the limit or an account lockout applies.

## Roll back

1. Stop Marshal.
2. Set the previous image tag in the compose file (or check out the previous version of the repository and rebuild).
3. Replace `marshal.db` with the `.bak` file taken before the migration (or a nightly backup).
4. Start Marshal.

## Check that it works

`docker compose logs marshal` shows a clean start, and `GET /health` is not `unhealthy`. After upgrading Marshal, update the Home Assistant integration from the same version. Its setup checks that Marshal supports API version 1.

## Related

::: cards
- [Database migrations](../development/database-migrations.md)
- [Supported versions](../reference/supported-versions.md)
:::
