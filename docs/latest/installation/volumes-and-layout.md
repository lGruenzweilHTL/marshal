---
icon: fa-solid fa-hard-drive
order: 20
description: "What lives in /config and /data, and what to back up."
---

# Volumes and layout

What lives in the install folder, in `/config` and in `/data`, and what to back up.

## The install folder

`install.sh` creates this folder on the host. Marshal itself sees only `config/`.

| Path | Content |
|---|---|
| `compose.yaml` | The services, ports and mounts. Pinned to one image version |
| `config/` | Mounted at `/config` |
| `secrets/` | One file per secret, mode 600, given to Marshal as Docker secrets. Never mounted as a folder |
| `update.sh` | The [update script](upgrading.md) of the installed release |
| `caddy/Caddyfile` | Only with a domain and the bundled Caddy |
| `backups/<date>-<time>/` | Copies of `compose.yaml`, `config/` and the proxy files, made before each update or settings change |
| `compose.yaml.new` | Only after an update or a settings change when you had edited `compose.yaml`: the new version to merge |

Back up this folder too: `secrets/` is not in the nightly backup.

## `/config`

Human-edited, git-friendly, no secrets. The installer asks whether admins may change it in the web UI ([config editor](../configuration/config-editor.md)): yes (default) mounts it writable and shares it with your user group, no mounts it read-only. Marshal watches it: risk rules, satellite profiles, skills, templates, tasks, plugins and MCP servers reload without restart. Models, authentication and most `marshal.yaml` sections need a restart. A reload that fails validation keeps the previous configuration and logs the error.

| Path | Content |
|---|---|
| `marshal.yaml` | Instance configuration |
| `risk.yaml` | Risk rules |
| `satellites.yaml` | Per-satellite profiles |
| `plugins.yaml` | Settings of plugins |
| `plugins/` | Plugins, one folder each |
| `mcp/` | MCP server files, one per server |
| `skills/` | Skills (`SKILL.md`) |
| `templates/` | Agent templates |
| `tasks/` | Task files. Marshal does not read this folder; the installer no longer creates it |

The configuration scanner rejects literal secrets in any file here. See [secrets](../guides/secrets.md).

## `/data`

Everything Marshal stores. Back this volume up.

| Path | Content |
|---|---|
| `marshal.db` | SQLite database |
| `marshal.db.<yyyyMMddHHmmss>.bak` | Copy taken before pending migrations ([upgrading](upgrading.md)) |
| `keys/` | ASP.NET Data Protection keys. They decrypt secrets stored in the database |
| `backups/<stamp>/` | Nightly backup: database copy, `keys`, memory exports (NDJSON) |
| `artifacts/` | Artifact files |
| `snapshots/` | Printer snapshots |
| `notes/` | Notes git repository (a clone when `notes.remote` is set) |
| `tls/` | Marshal's own HTTPS certificate and its root, private keys included (only with `http.localCertificate`). Mode 700 |
| `cache/renditions/` | Disposable cache of rendered 3D pages (at most 512 MB) |

> [!IMPORTANT]
> Without `/data/keys` the secrets stored in the database cannot be decrypted. The nightly backup includes the keys.

## Nightly backup

The system task `maintenance.backupSchedule` (default `0 3 * * *`, in the owner's time zone) writes an SQLite online backup, copies `keys` and exports memory. `maintenance.backupCopies` (default 7) copies are kept. The backups live inside `/data`, which is the same disk as everything else, so also copy them off the host. See [backups and restore](../guides/backups-and-restore.md).

## Environment overrides

`MARSHAL__Paths__Config`, `MARSHAL__Paths__Data` and `MARSHAL__Paths__Secrets` move the directories.

## Related

::: cards
- [Data directory reference](../reference/data-directory.md)
- [Docker Compose](docker-compose.md)
:::
