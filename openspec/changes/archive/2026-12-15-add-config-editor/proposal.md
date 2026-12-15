# Proposal

## Why

Today the web UI only shows the configuration; every change means editing YAML on the host (or in git) and waiting for
the watcher. Admins want to change risk rules, satellites, MCP servers, skills, templates and `marshal.yaml` settings
from the web UI, but the files under `/config` must stay the single source of truth: what is on disk is what runs, the
files stay commented and git-friendly, and edits made outside the UI keep working.

## What Changes

- The web UI becomes an editor **of the files**, not of a second copy: a save writes the file under `/config`, and the
  existing watcher reloads it. No configuration is stored in the database.
- **Patch in place**: form edits change only the affected YAML values (or add a key with matching indentation), so
  comments, key order, blank lines and untouched values stay byte-for-byte unchanged.
- **Raw editor fallback**: every editable file can also be edited as text (YAML, or Markdown with frontmatter).
- **Safe save flow**: optimistic concurrency on the file's content hash (`409` when the file changed on disk), a dry
  run of the same checks the reload runs (secret scan, parsing, validation) before anything is written (`422`, file
  untouched), atomic write, a copy of the previous version in `/data/config-history`, and an audit entry with the
  diff.
- **Forms** for `risk.yaml`, `satellites.yaml`, `mcp/*.yaml`, the frontmatter of `skills/*/SKILL.md` and
  `templates/*.md`, and the sections of `marshal.yaml`.
- `marshal.yaml` forms show each value's source (`default` / `marshal.yaml` / `MARSHAL__…` variable), lock values set
  by environment variables, and mark saved values that need a restart as "restart pending".
- Fields ending in `Secret` are chosen from the secret names `ISecretStore` knows; "new secret" stores the value as a
  database secret, and only the name is written to the file.
- Creating and deleting MCP server files, skills (folder with `SKILL.md`) and templates, confined to their directory.
- Editing is available only when `/config` is writable; with a read-only mount (today's example compose file) the view
  stays read-only and says why. The example compose file documents both mounts.
- Editing is refused in demo mode.

## Non-goals

- No configuration in the database and no export or sync between database and files.
- No git operations (commit, pull, push) on `/config`; history and undo use `/data/config-history` only.
- No agent tool that edits configuration: only admins in the web UI and the admin-scoped API can edit.
- No editing of secret values inside configuration files (they never contain values) and no changes to secret
  resolution.
- No editing of `/config/tasks/*.yaml`: these are example arguments for `tasks.create`; tasks live in the database and
  already have their own UI.
- No hot reload of settings that need a restart today (models, auth); this change only shows that a restart is
  pending. No restart button.
- No multi-file transactions: each save changes exactly one file.
- No new API version: the new endpoints are additions to v1.

## Capabilities

### New Capabilities
- `config-editing`: editing `/config` files through the web UI and the admin API — the file as the source of truth,
  in-place patching, raw editing, the save flow (concurrency, dry-run validation, atomic write, history, audit),
  value sources and restart-pending state, secret name fields, creating and deleting files, writability and demo
  mode.

### Modified Capabilities
- `config-view`: the view is no longer read-only; it links to editing where `config-editing` allows it and keeps
  showing the effective configuration and reload errors.

## Impact

- **API** (v1, additive, `admin` scope): file listing with writability and hashes, file read, file save
  (`If-Match`), patch save, dry-run validate, create, delete, history list and restore. OpenAPI document and generated
  SPA client change.
- **Marshal.Core**: a comment-preserving YAML patcher (on the YamlDotNet parser's event positions), a validation entry
  point per file kind that checks text without loading it (`YamlConfigFile<T>`, MCP server, skill and template
  loaders), a config file store behind a small interface (read, write atomically, history).
- **Marshal.Api**: new config editing endpoints next to `ConfigEndpoints`; value source and restart-pending info for
  `marshal.yaml` sections.
- **Web**: config editor views (forms per file kind, raw editor, conflict and validation states, history), preview
  scenarios and screenshots.
- **Deploy and docs**: `docker-compose.yml` comment on `rw` vs `ro` for `/config`; docs pages for the config editor
  (English and German); flow diagram for the save flow.
- **Demo**: `Marshal.Demo` needs no new simulation; the API refuses edits in demo mode.
- No new packages expected (YamlDotNet is already referenced); the raw editor uses a plain textarea with the existing
  code highlighter unless design decides otherwise.
