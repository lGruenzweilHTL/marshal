# Tasks

## 1. YAML patcher

- [x] 1.1 Write failing `Marshal.Core.Tests` cases for `YamlTextPatcher`:
  - `set` of a plain, quoted and block scalar keeps the comments before, beside and after it
  - an empty operation list returns the input byte-for-byte
  - `add` appends a mapping entry at the end of its mapping with the mapping's indentation (nested and top level)
  - `append` adds a block sequence item, and a flow sequence item
  - `remove` deletes an entry including its own trailing comment, and no other lines
  - `set` on a path that doesn't exist yet creates the missing mappings
  - anchors, aliases, tags and merge keys on the path return `config.raw_only`
  - each file in `deploy/config.example` patched with no changes round-trips exactly

  Verify: `dotnet test --project tests/Marshal.Core.Tests` fails on exactly these cases.
- [x] 1.2 Add `IYamlPatcher` and the patch operation types, and implement `YamlTextPatcher` on YamlDotNet parser events and marks. It re-parses every result and checks the patched values. Verify: the tests from 1.1 pass.

## 2. File kinds and shared validation

- [x] 2.1 Write failing tests showing that the text validation of `YamlConfigFile<T>` (scan, deserialize, validate) and the reload return the same errors for the same text, for risk and satellites. Verify: the tests fail.
- [x] 2.2 Split `YamlConfigFile<T>.Read()` into file reading and a static text validation that returns every error with key path and line. Verify: the tests from 2.1 and all existing `YamlConfigFile` tests pass.
- [x] 2.3 Write failing tests for per-file text validation in `YamlMcpServerCatalog`, `FileSkillCatalog` and `FileTemplateCatalog` (valid file, literal secret, invalid frontmatter, bad name). Verify: the tests fail.
- [x] 2.4 Extract the per-file parsing of the three catalogs into static text validation functions that the catalogs' loading also uses. Verify: the tests from 2.3 and the existing catalog tests pass.
- [x] 2.5 Write failing tests for `marshal.yaml` validation from text: an invalid option is reported with its key path, a literal secret is reported without its value, and an environment variable that overrides a key is applied. Verify: the tests fail.
- [x] 2.6 Extract the configuration stage of startup into a function over an `IConfiguration`, and use it at startup and in `MarshalYamlFileKind`. Verify: the tests from 2.5 and the existing startup failure tests pass.
- [x] 2.7 Add `IConfigFileKind` with the six kinds (`RiskFileKind`, `SatellitesFileKind`, `MarshalYamlFileKind`, `McpServerFileKind`, `SkillFileKind`, `TemplateFileKind`): path patterns, naming rules, validation, reload and the restart-only flag. Test that each kind matches only its own paths and that `tasks/` matches none. Verify: the tests pass.

## 3. File store and history

- [x] 3.1 Write failing tests for `FileConfigFileStore` in a temp directory:
  - `..`, absolute paths and symbolic links that leave the directory are refused
  - the version is the SHA-256 of the bytes, with a fixed version for a missing file
  - a write with a stale version fails with `config.conflict`
  - a write replaces the file atomically and keeps its file mode
  - no temp file is left behind
  - the writability probe reports a read-only directory

  Verify: the tests fail.
- [x] 3.2 Implement `IConfigFileStore` / `FileConfigFileStore` with per-file locks. Verify: the tests from 3.1 pass.
- [x] 3.3 Write a failing test that `ConfigDirectoryWatcher` fires on a rename-over write for `*.yaml` and `*.md`, and not for the temp file name alone. Verify: the test fails, or passes without code changes (then record that in the test name).
- [x] 3.4 Make the watcher pass 3.3 if it needed changes (no change was needed: the test `Watch_RenameOverWrite_NoChangeNeeded_Fires` passed on the unchanged watcher). Verify: the test from 3.3 passes.
- [x] 3.5 Write failing tests for `FileConfigHistory`: copy, list newest first, read, prune to `configEditing.historyLimit`, and folder copies for skills. Verify: the tests fail.
- [x] 3.6 Implement `IConfigHistory` / `FileConfigHistory` under `/data/config-history`, and add the `configEditing.historyLimit` option (default 50, range 1–1000) with validation. Verify: the tests from 3.5 pass, and an out-of-range limit fails startup with the key path.

## 4. Save pipeline

- [x] 4.1 Write failing tests for `ConfigEditor` with fake store, history, kind and audit:
  - demo mode, then a read-only directory, then a conflict are refused in that order
  - a validation failure writes nothing and keeps no history copy
  - a successful save keeps a history copy, writes, reloads and audits the path and line diff
  - restore works like a save, audited as a restore
  - create checks naming rules
  - delete needs the current version and keeps a history copy

  Verify: the tests fail.
- [x] 4.2 Implement the line diff (Myers) with its own tests, then `IConfigEditor` / `ConfigEditor`. Verify: the tests from 4.1 and the diff tests pass.
- [x] 4.3 Write failing tests for `ConfigurationRootValueSources`: each source (default, `marshal.yaml`, `MARSHAL__` variable named exactly) is reported, and a key changed in the file since startup is restart pending. Verify: the tests fail.
- [x] 4.4 Implement `IConfigValueSources` in Marshal.Api with the startup snapshot. Verify: the tests from 4.3 pass.

## 5. Schemas for forms

- [x] 5.1 Write failing tests showing that the schema export of each form kind uses camelCase names, maps validation attributes to `minimum`, `maximum`, `pattern` and `enum`, and marks `*Secret` properties with `x-marshal: secretName`, `TimeSpan` properties as `duration` and `marshal.yaml` sections as `restartRequired`. Verify: the tests fail.
- [x] 5.2 Implement the schema export with `JsonSchemaExporter` and the `x-marshal` hints. Report raw-only paths per file from the patcher. Verify: the tests from 5.1 pass, and every example file has no raw-only path except the ones the tests list.

## 6. API

- [x] 6.1 Write failing `Marshal.Api.Tests` cases for the endpoints in design §9:
  - non-admin gets 403
  - list with versions and writability
  - read with schema and values
  - raw `PUT` with `If-Match`, and create with `If-None-Match: *`
  - `PATCH`, validate, `DELETE`, history list, history read and restore
  - 409 `config.read_only`, `config.demo` and `config.conflict`
  - 422 `config.invalid` without values, and 404 `config.not_editable` for `tasks/briefing.yaml`
  - a traversal path gets 400
  - `GET /config/sources`

  Verify: the tests fail.
- [x] 6.2 Map the endpoints on the v1 group, each with a name, a description and the `ConfigEditing` tag. Verify: the tests from 6.1 pass.
- [x] 6.3 Add an `editable` flag to the config summary (writability and demo mode) and test it. Verify: the test passes.
- [x] 6.4 Write a test that no registered tool source exposes a tool that writes under `/config`. Verify: the test passes.
- [x] 6.5 Regenerate the OpenAPI document and the client types with `npm run gen:api`. Verify: `web/openapi/v1.json` and `web/src/api/schema.d.ts` have the new paths, and `npm run build` passes.

## 7. Web: raw editor and save states

- [x] 7.1 Write failing Vitest cases against the fake server for the config editor's raw mode:
  - load, edit and save with `If-Match`
  - 422 errors shown at their lines
  - 409 conflict offers reload and "show my changes"
  - read-only and demo states hide save
  - the validate call is debounced while typing

  Verify: `npm test` fails on these cases.
- [x] 7.2 Build the config editor route under Settings (admin only): a file list grouped by kind, and the raw editor (textarea with the existing YAML or Markdown highlighting), conflict and error states, and German and English text. Verify: the tests from 7.1 pass.
- [x] 7.3 Add edit links and the read-only note to the config view, with Vitest cases for the `editable` flag. Verify: the tests pass.
- [x] 7.4 Add history to the editor (list, diff with the MCP approval diff view, restore) with Vitest cases. Verify: the tests pass.

## 8. Web: forms

- [x] 8.1 Write failing Vitest cases for the schema form renderer:
  - string, number, boolean, enum, list and map fields
  - `duration` and `secretName` widgets
  - raw-only sections linked to the raw editor
  - changes sent as patch operations, nothing sent for an unchanged form

  Verify: the tests fail.
- [x] 8.2 Implement the schema form renderer and its widgets. The secret name widget lists instance secrets and creates a new one through the secret API before patching. Verify: the tests from 8.1 pass.
- [x] 8.3 Write failing Vitest cases for the `marshal.yaml` form: source badges, fields locked when set by an environment variable, and a restart pending banner with the changed keys. Verify: the tests fail.
- [x] 8.4 Implement the `marshal.yaml` sections view with `/config/sources`. Verify: the tests from 8.3 pass.
- [x] 8.5 Add create and delete for MCP servers, skills and templates (name dialog, delete confirmation), with Vitest cases. Verify: the tests pass.
- [x] 8.6 Add the config editor to preview mode: `normal` is editable, `demo` refuses edits, `failing` returns a 422 and a conflict, and `empty` is read-only. Add the editor to the screenshot sweep. Verify: `npm run screenshots` produces the editor pages in both languages and the layout checks pass.

## 9. Deployment and docs

- [x] 9.1 Comment the `/config` mount in `deploy/docker-compose.yml` (`ro` keeps today's read-only view, `rw` enables the editor and needs a directory mount) and add `configEditing.historyLimit` to `deploy/config.example/marshal.yaml`. Verify: the example config passes the startup checks in the existing example-config test.
- [x] 9.2 Write the docs page for the config editor in English and German under `docs/configuration/`, and update `docs/configuration/index` (both languages): file as source of truth, rw mount, restart pending, history, secrets. Verify: `npx clay-doc@5 check` reports no problems.
- [x] 9.3 Add the save flow diagram (English and German Mermaid snippets in `docs/_diagrams/`) and include it in the new page. Verify: it renders in `npx clay-doc@5 dev` and is at most about 800 px wide.
- [x] 9.4 Add the editing endpoints to the API docs where the config API is described, and update CLAUDE.md's repository map line for Marshal.Core (config editing). Verify: `npx clay-doc@5 check` passes.

## 10. Integration check

- [x] 10.1 End to end against a temp `/config` copy of `deploy/config.example` in `WebApplicationFactory`:
  - a form patch of `risk.yaml` changes the tier of the next turn's guard decision
  - a raw edit of a skill reloads the catalog
  - an outside edit between read and save returns 409
  - every changed file differs from the original only in the edited lines

  Verify: the test passes.

## Workflow follow-up

- Sync the delta specs and archive the change after review (`opsx:sync`, `opsx:archive`).
