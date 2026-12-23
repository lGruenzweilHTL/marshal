---
icon: fa-solid fa-pen-to-square
description: "How admins edit the files in /config from the web UI, and what the editor guarantees: file as source of truth, history, restart pending, secrets."
---

# Config editor

Admins edit the files in `/config` from the web UI under **System > Configuration**. The editor changes the files on disk; it adds no second store. This page covers its rules and its API.

## What you can edit

| Path | Kind | Editor | Effect of a save |
|---|---|---|---|
| `marshal.yaml` | `marshal` | Form and raw | Restart pending. Marshal reads the file at startup only. |
| `risk.yaml` | `risk` | Form and raw | Reloads at once. |
| `satellites.yaml` | `satellites` | Form and raw | Reloads at once. |
| `plugins.yaml` | `plugins` | Form and raw | Reloads at once. |
| `mcp/*.yaml` | `mcp` | Form and raw | Reloads at once. |
| `skills/<name>/**` | `skill` | Frontmatter form of `SKILL.md`, raw for all files | Reloads at once. |
| `templates/*.md` | `template` | Frontmatter form, raw | Reloads at once. |

`tasks/` is not editable: Marshal does not read it. Files in `plugins/<id>/` are read-only in the web UI: you [approve](../guides/integrations/plugins.md#approve-a-plugin) them there and change them on disk. You can create and delete files of the editable kinds. Deleting `skills/<name>/SKILL.md` deletes the whole skill folder.

## Rules

- **The file is the source of truth.** A save validates the text, then replaces the file atomically. The form patches only the lines you changed, so comments, key order and quoting stay as they are. Parts a form cannot edit safely (anchors, aliases, tags, multi-document files) are raw-only.
- **Same checks as startup.** A save uses the validators of the file's kind, including the literal-secret scan. Errors carry the key path and line, never a value. An invalid file is not written.
- **No lost edits.** Every read returns the file's version (a SHA-256 of its bytes, `absent` for a missing file). A save sends it back. If the file changed on disk in between, the save fails with `409 config.conflict` and you reload.
- **Reload.** A saved file of a reloading kind is reloaded at once. If the reload fails, the file stays saved, and the response carries `reloadError`; the previous configuration stays active (see [restart or reload](index.md#restart-or-reload)).
- **Restart pending.** A saved `marshal.yaml` shows which keys differ from the values Marshal started with. The values apply after a restart. A key set by a `MARSHAL__` environment variable shows the variable's name as its source and is not editable in the form, because the variable wins. The variable's value is never shown.
- **Secrets.** `/config` holds secret names only, so the editor shows and saves names. A field ending in `Secret` offers the known secret names. A new secret entered there is stored through the secret store as an instance secret; the file gets only its name, and no response or audit entry contains the value. A literal secret in any saved text is rejected.
- **No model access.** The agent has no tool that writes configuration.

## History

Every save, create, delete and restore first copies the previous file to `<data>/config-history`. The copies are per file (per skill folder for skills). Marshal keeps the newest `configEditing.historyLimit` copies of each and prunes older ones on every save. You can view a copy as a diff, and restore it as a normal save, which makes its own copy. A deleted skill is restorable the same way.

## Read-only and demo mode

The editor is read-only, with the reason shown, when:

- `/config` is mounted read-only (`:ro` in `compose.yaml`), or
- [demo mode](marshal-yaml/demo.md) is on. The editor in demo mode shows the files, validates drafts and shows diffs, but never saves.

Mount `/config` as a read-write directory to enable saving. Mount the directory itself, not single files, because a save replaces the file atomically. The installer asks whether to do this ([the question](../installation/installer-questions.md#6-config-editor)) and then also gives `config/` to your user group with group write, so you and Marshal can both edit the files. To switch later, run the installer again, or change `:ro` to `:rw` in `compose.yaml` and follow the comment above that line.

```yaml [deploy/docker-compose.yml]
volumes:
  - ./config:/config
```

## Save flow

A save validates before it writes and keeps a copy before it replaces.

<!--@include: ../_diagrams/config-save.md-->

Every write adds an audit entry (`config.save`, `config.create`, `config.delete` or `config.restore`) with the path and the changed lines, never secret values. When the old file held a literal secret or was not valid YAML, the entry leaves the changed lines out.

## Keys

| Key | Type | Default | Description |
|---|---|---|---|
| `configEditing.historyLimit` | integer, 1 to 1000 | `50` | Copies of previous versions kept per file. |

Startup fails when the value is outside the range.

## API

All routes are under `/api/v1`, need scope `admin` and appear in the OpenAPI document. A path after the route is the file path relative to `/config` with plain slashes, for example `skills/weather/SKILL.md`.

| Route | Purpose |
|---|---|
| `GET /config/files` | Editable files with kind, version, `requiresRestart` and `reloadError`; `editable` and `blockedReason` (`demo`, `readOnly`). |
| `GET /config/files/{path}` | Text, version (also as `ETag`), `schema`, `values` and `rawOnlyPaths` for the form. |
| `PUT /config/files/{path}` | Save the text. Send `If-Match: "<version>"` to replace, or `If-None-Match: *` to create. |
| `PATCH /config/files/{path}` | Apply `set`, `remove`, `append` and `add` operations on key paths, with `If-Match`. |
| `DELETE /config/files/{path}` | Delete a file, with `If-Match`. |
| `POST /config/validate/{path}` | Validate a `text` or a list of `operations` without saving. Works when editing is blocked. |
| `GET /config/history/{path}` | List history copies, newest first. |
| `GET /config/history-entries/{id}/{path}` | Read one copy. |
| `POST /config/restore/{id}/{path}` | Restore a copy, with `If-Match` (the current version, `absent` for a deleted file). |
| `GET /config/sources` | Where each `marshal.yaml` key comes from (`default`, `file`, `variable`) and the keys with a restart pending. |

`GET /config` also reports `editable` and `editBlockedReason`.

A write returns `{ path, version, reloadError, restartRequired }`. Errors are problem documents with a `code`:

| Status | Codes |
|---|---|
| 400 | `config.invalid_path`, `config.invalid_request` |
| 404 | `config.not_found`, `config.not_editable` |
| 409 | `config.conflict`, `config.read_only`, `config.demo` |
| 422 | `config.invalid` (with `errors[]` of `path`, `line`, `column`, `message`), `config.raw_only` and other patch refusals |
| 428 | `config.precondition_required` (no `If-Match` or `If-None-Match`) |

## Related

::: cards
- [Configuration](index.md)
- [Secrets reference](secrets-reference.md)
- [`demo`](marshal-yaml/demo.md)
:::
