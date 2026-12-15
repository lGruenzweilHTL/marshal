# Design

## Context

See proposal.md (Why) and `specs/config-editing/spec.md` for the requirements. Current state that shapes the approach:

- `YamlConfigFile<T>` (risk, satellites) reads a file, runs the literal secret scan, deserializes, validates, and on a
  failed reload keeps the previous value. `FileSkillCatalog`, `FileTemplateCatalog` and `YamlMcpServerCatalog` do the
  same per file in their directories. All of them reload through `IConfigWatcher`.
- `marshal.yaml` is added to `IConfiguration` with `reloadOnChange: false`; environment variables `MARSHAL__…` layer
  over it. Options are validated in the configuration stage of startup (`MarshalConfiguration`).
- `ConfigEndpoints` serves a read-only summary under `/api/v1/config` (admin policy).
- The example compose file mounts `./config:/config:ro`.
- YamlDotNet's serializer and representation model drop comments; the parser keeps exact start and end positions for
  every event.
- The web code highlighter already supports `yaml` and `markdown`.

## Goals / Non-Goals

**Goals:**
- One save pipeline for every file kind and every edit style (form patch, raw text, create, delete, restore).
- Reuse each file kind's existing checks for the dry run, so the dry run can never drift from what the reload accepts.
- Text-preserving patches that are pure functions (text in, text out) and easy to test thoroughly.

**Non-Goals:**
- A general-purpose YAML editor library: the patcher supports the constructs the config files use (block mappings,
  block and flow sequences, flow mappings as whole values, plain and quoted scalars, block scalars) and refuses
  anything else with "raw only".
- Live collaborative editing or locks held by the UI.

## Decisions

### 1. The file is the only store; the editor writes and then reloads

A save writes the file and then calls the same `Reload()` the watcher calls for that file kind, so the response can
report the applied state (or the reload error). The watcher's own reload follows and is idempotent.
*Alternative*: configuration in the database with YAML export — rejected: two writers, sync and conflict rules,
and outside edits would be overwritten.

### 2. New interfaces (all in `Marshal.Core.Configuration.Editing` unless noted)

| Interface | Purpose | v1 implementation |
|---|---|---|
| `IConfigFileStore` | Resolve and guard paths, list editable files, read content + version, write atomically with an expected version, delete, report writability | `FileConfigFileStore` |
| `IConfigFileKind` | One per file kind: path pattern, naming rules, `Validate(text)` returning every error, `Reload()`, restart-only flag | `RiskFileKind`, `SatellitesFileKind`, `MarshalYamlFileKind`, `McpServerFileKind`, `SkillFileKind`, `TemplateFileKind` |
| `IYamlPatcher` | Apply patch operations to YAML text, keeping everything else | `YamlTextPatcher` |
| `IConfigHistory` | Copy previous content, list copies, read one, prune | `FileConfigHistory` (`/data/config-history`) |
| `IConfigEditor` | The save pipeline: concurrency, patch or replace, validate, history, write, reload, audit | `ConfigEditor` |
| `IConfigValueSources` | Source of each `marshal.yaml` key (default / file / variable) and restart-pending keys | `ConfigurationRootValueSources` (Marshal.Api, over the file and the startup environment) |

`IConfigFileKind.Validate` reuses the existing code: `YamlConfigFile<T>.Read()` is split so the text-based part
(scan, deserialize, validate) is a static function both the reload and the dry run call; the three catalogs get the
same split for one file. `MarshalYamlFileKind` builds an in-memory `IConfiguration` from the candidate text plus the
real environment variables and runs the configuration stage's options validation and secret checks on it.

### 3. Save pipeline

```
request ─▶ demo? read-only? ─▶ resolve path + kind ─▶ per-file lock
        ─▶ version check (SHA-256 of bytes == If-Match) ─▶ build text (patch ops | raw text)
        ─▶ kind.Validate(text) ── errors ─▶ 422, nothing written
        ─▶ history.Copy(old) ─▶ store.WriteAtomic(text) ─▶ kind.Reload() ─▶ audit (path, line diff) ─▶ 200 + new version
```

- **Version**: hex SHA-256 of the file bytes, sent as `ETag` and expected as `If-Match`; a missing file has a fixed
  "absent" version, so creation uses the same check.
- **Atomic write**: write `.<name>.<guid>.tmp` in the same directory, flush, then `File.Move(overwrite: true)`. Temp
  names never match the watcher globs (`*.yaml`, `*.md`). The file mode of the replaced file is copied to the new one.
- **Per-file lock**: an in-process `SemaphoreSlim` per resolved path, so two UI saves can't both pass the version
  check. Outside editors are covered by the version check alone.
- **Line diff** for the audit: a small Myers diff in Core (no package); the web reuses the MCP approval diff view to
  show history differences.

### 4. Patch operations, server side

The form sends operations, not YAML: `set(path, value)`, `remove(path)`, `append(path, value)` (sequence item) and
`add(path, key, value)` (mapping entry). Paths are key and index segments (`satellites.kitchen.verbosity`,
`rules[2].tier`). `YamlTextPatcher` parses the text into events with marks, finds the node of the path, and replaces
exactly the character range of that value; new entries are rendered with YamlDotNet's emitter for the value only and
inserted at the end of the mapping or sequence at its indentation. When a path ends in a construct it cannot edit
safely (anchors, aliases, tags, merge keys, a flow mapping that must change inside), it returns `config.raw_only`
for that path. The SPA therefore needs no YAML library.
*Alternative*: patch on the client — rejected: a second YAML implementation in TypeScript that must match the
server's.

### 5. Forms come from a schema of the bound types

The form view is driven by a JSON Schema exported from the types each kind binds (`RiskRulesFile`, `SatellitesFile`,
MCP server, frontmatter types, `marshal.yaml` options classes) with `System.Text.Json.Schema.JsonSchemaExporter`
(BCL, camelCase naming, validation attributes mapped to `minimum`, `pattern`, `enum`), plus `x-marshal` hints:
`secretName`, `duration`, `restartRequired`. A read returns the schema, the parsed values and the list of raw-only
paths. One generic Vue form renderer covers all kinds, with custom widgets for secret names, durations, risk tiers
and tool patterns.
*Alternative*: hand-written forms per file — faster for two files, but `marshal.yaml` alone has more than a dozen
sections and grows with every integration.

### 6. Value sources and restart pending

`ConfigurationRootValueSources` mirrors the configuration layering for each key without reading the providers: a variable
in the startup environment → its name (`MARSHAL__` + key with `__`), a key in `marshal.yaml` → the file, otherwise the
default. At startup it keeps the flattened `marshal.yaml` key/value map; restart pending is the set of keys whose flattened value
in the current file differs from that snapshot. Every `marshal.yaml` key counts as restart-required, because the file
is not reloaded at all today.

### 7. Writability and demo mode

Writability is probed when the file list is requested: create and delete a temp file in `/config`. A failed probe
makes every write endpoint return `config.read_only`. Demo mode is checked first in `ConfigEditor`. The example
compose file keeps `:ro` and gets a comment explaining that `rw` enables the editor.

### 8. Secrets from forms

Secret name widgets list instance secret names through the existing `/api/v1/secrets/instance` list; "new secret"
calls the existing create endpoint first and then sets the name with a patch. The config editing API never receives
secret values.

### 9. API (v1, additive, `admin` policy, tag `ConfigEditing`)

- `GET /config/files` — editable files with kind, version, writability, last reload error.
- `GET /config/files/{*path}` — content, version, and for form kinds the schema, values and raw-only paths.
- `PUT /config/files/{*path}` — raw save (`If-Match`; `If-None-Match: *` creates).
- `PATCH /config/files/{*path}` — patch operations (`If-Match`).
- `POST /config/validate/{*path}` — dry run of raw text or patch operations.
- `DELETE /config/files/{*path}` — delete (`If-Match`); a skill path deletes its folder.
- `GET /config/history/{*path}`, `GET /config/history-entries/{id}/{*path}`, `POST /config/restore/{id}/{*path}`.

ASP.NET routing allows a catch-all only as the last segment, so the operations below a file path put the path last.
- `GET /config/sources` — value sources and restart-pending keys of `marshal.yaml`.

Error codes: `config.read_only`, `config.demo`, `config.conflict`, `config.invalid` (422 with a list of
`{ path, line, column, message }`), `config.raw_only`, `config.not_editable` (404),
`config.precondition_required` (428, neither `If-Match` nor `If-None-Match`), `config.invalid_request` (400).

### 10. No model-facing tools

This change adds no tool, so there is no risk tier to set. Tool registration is unchanged; a test asserts that no
registered tool source exposes a config editing tool.

### 11. Configuration of the editor

`configEditing.historyLimit` in `marshal.yaml` (default 50 copies per file, 1–1000).

## Risks / Trade-offs

- [The patcher corrupts a file in an edge case] → It is a pure function with test cases for every construct
  in `deploy/config.example`; every patched result is parsed again and compared with the expected values before
  validation, and it refuses with `config.raw_only` rather than guessing.
- [The dry run and the reload drift apart] → Both call the same static validation function; a test runs every
  example file through both.
- [Writes from the container create files owned by the container user on the host] → Documented in the deployment
  docs; the mode of replaced files is kept.
- [The watcher sees the atomic rename as delete + create] → The watcher already reloads on any matching change; a
  test covers rename-over with `ConfigDirectoryWatcher`.
- [`marshal.yaml` validation needs the full configuration stage, which is startup code] → It is extracted into a
  function that takes an `IConfiguration`; startup calls the same function.
- [Single files bind-mounted into the container can't be replaced by rename] → Only directory mounts are supported
  for editing; with a file bind mount the probe for that file fails and it is shown as read-only.
- [An admin locks themselves out by breaking auth settings] → `marshal.yaml` changes only apply after a restart, and
  history plus the host's file stay available; startup reports the error clearly.

## Migration Plan

No data migration. Existing deployments keep `:ro` and see no change apart from a "read-only" note in the config
view. To enable the editor, change the mount to `rw` and restart. Rollback: switch the mount back to `:ro`.

## Open Questions

- Whether secret names from environment variables and `/run/secrets` files should also appear in the secret name
  widget (needs a names-only listing on `ISecretStore`); the widget works with free text in the meantime.
