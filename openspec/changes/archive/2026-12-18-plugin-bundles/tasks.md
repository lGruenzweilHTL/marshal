# Tasks

Run builds and tests with the resource-limited command from `docs/development/building-and-testing.md`. In every pair,
the test task comes first and must fail for the expected reason before the implementation starts.

## 1. Project setup

- [x] 1.1 Add `Marshal.Plugins` and `Marshal.Plugins.Tests`, pin `Jint` in `Directory.Packages.props`, update the package index, repository map and `docs/_diagrams/packages.md`; verify the solution builds and `npx clay-doc@5 check` reports no problems

## 2. Bundles and settings

- [x] 2.1 Write failing manifest tests: valid bundle, folder/id mismatch, unknown key, unsupported `apiVersion`, cautious defaults, non-`GET` means persists, reserved and bundled ids, fixed URL not `https`
- [x] 2.2 Implement the manifest model and parser with file and key positions in errors; verify 2.1 passes
- [x] 2.3 Write failing `DirectoryPluginSource` tests: size and count limits, non-UTF-8 file, symbolic link, credential-looking text, stable fingerprint, fingerprint changes with any path or byte
- [x] 2.4 Implement `IPluginSource` and `DirectoryPluginSource`; verify 2.3 passes
- [x] 2.5 Write failing settings tests: types, defaults, required values, unknown plugin or key, URL for a fixed connection, fingerprint format, startup failure, broken reload keeps the old values, secret references listed
- [x] 2.6 Implement `IPluginSettingsSource`, `YamlPluginSettings` and the secret reference source; verify 2.5 passes
- [x] 2.7 Document the `plugin.yaml` and `plugins.yaml` formats in `docs/configuration/` (English and German) and add a commented `deploy/config.example/plugins.yaml`; verify `clay check` and the example config test pass

## 3. Script host

- [x] 3.1 Write failing sandbox tests, one per row of the spike table in design.md, plus: remaining globals equal the allowlist, no .NET members reachable, import refused, state not shared between calls, limit errors not catchable
- [x] 3.2 Implement `IPluginScriptHost` and `JintScriptHost` (parse, export check, engine per call, prelude, limits, concurrency); verify 3.1 passes
- [x] 3.3 Write failing result tests: text, JSON, dates, nested bomb ends quickly with `plugin.output_too_large`, cycles, `async` export rejected
- [x] 3.4 Implement the bounded result writer; verify 3.3 passes
- [x] 3.5 Write failing error tests: `marshal.fail` codes, unhandled connection error, script bug with line in the log, script text withheld from the model for untrusted tools
- [x] 3.6 Implement error mapping; verify 3.5 passes

## 4. HTTP access

- [x] 4.1 Write failing tests against an in-process server: full URL, `//host`, `..` and encoded forms, undeclared method, redirect not followed, request and response limits, forbidden headers, cancelled turn aborts the request
- [x] 4.2 Implement `IPluginHttp` and `PluginHttpClient`; verify 4.1 passes
- [x] 4.3 Write failing credential tests: each authentication kind, replaced secret, secret and name unreachable from the script, value absent from errors and logs, certificate pinning match and mismatch, `GET` retried and `POST` not
- [x] 4.4 Implement authentication, pinning and retries; verify 4.3 passes

## 5. Approval and registration

- [x] 5.1 Write failing `EfPluginApprovals` tests: pending, approve, reject, withdraw, stale fingerprint, approved files kept for an update
- [x] 5.2 Add the entity, migration and `EfPluginApprovals`, and update the ER diagram; verify 5.1 and the migration tests pass
- [x] 5.3 Write failing catalog tests: new plugin inactive and its script never run, any file change deactivates, restored content is active again, a running call keeps the approved code, one broken plugin does not affect others, missing setting named, disabled plugin
- [x] 5.4 Implement `IPluginCatalog`, hot reload, `plugin.pending` and `plugin.invalid` health warnings and the single owner notification; verify 5.3 passes
- [x] 5.5 Write failing risk engine and registry tests: approved plugin's `safe` counts, `risk.yaml` wins in both directions, MCP tools still default to `confirm`, bundled plugin in a reserved namespace, `/config` plugin refused there, taint source `plugin:<id>`, tainted run escalates a non-`GET` tool
- [x] 5.6 Implement `TrustsDeclaredTiers`, the plugin tool source and plugin tools; verify 5.5 passes and branch coverage of guard and risk engine stays at 100 %
- [x] 5.7 Write failing skill tests: plugin skill appears and disappears with the plugin, a `/config` skill of the same name wins
- [x] 5.8 Implement `ISkillSource`, the composite catalog and `PluginSkillSource`; verify 5.7 and the existing skill tests pass
- [x] 5.9 Update the security model, tool visibility, untrusted content, skills format, health and data directory pages (English and German); verify `clay check` passes

## 6. API, command and web UI

- [x] 6.1 Write failing API tests: list and read for admins only, no secret values, decision by a signed-in admin only, 409 `plugin.changed`, read-only `/config`, audit entry, `plugins.yaml` editable and `plugins/**` refused
- [x] 6.2 Implement the endpoints and the `plugins.yaml` file kind, and regenerate the OpenAPI document and client types; verify 6.1 passes and the document only gained entries
- [x] 6.3 Write failing tests for `marshal plugins validate`: valid summary, several errors at once, exit codes, no database or network, script not run
- [x] 6.4 Implement the command and document it in `docs/reference/cli.md` (English and German); verify 6.3 passes
- [x] 6.5 Write failing component tests: states, permission summary first, changed permissions marked, file differences, markup shown as text, stale decision reloads, withdraw asks first
- [x] 6.6 Build the plugin list and approval screen in the config view with German and English texts and preview scenarios; verify 6.5, `npm run build` and the screenshot sweep pass, and look at the screenshots on phone and desktop widths

## 7. Proxmox as a bundled plugin

- [x] 7.1 Move the 22 Proxmox tests to `Marshal.Plugins.Tests` behind a small harness that can run the old and the new version, and add cases for time format, 401 text, untainted run and filler lines; verify they pass with the C# version
- [x] 7.2 Write failing `EmbeddedPluginSource` and `ProxmoxPluginSettings` tests: active without approval, hidden without `proxmox.url`, existing startup validation messages, `proxmox` in `plugins.yaml` refused
- [x] 7.3 Implement both and write `Bundled/proxmox/plugin.yaml` and `plugin.js`; verify 7.1 passes with the plugin and 7.2 passes
- [x] 7.4 Remove `Marshal.Integrations.Proxmox` and update registration, schema, solution, CLAUDE.md, package diagrams and the integration docs; verify the solution builds, `ProxmoxHostTests` pass unchanged and no reference to the old project remains

## 8. Author guide and templates

- [x] 8.1 Add a JavaScript plugin template with a TypeScript definition of `marshal`; add a test that the template passes validation and that the definition lists exactly the functions the host provides
- [x] 8.2 Add a container plugin template (small MCP server, Dockerfile, compose fragment, `mcp/<id>.yaml`); verify it builds and Marshal lists its tools
- [x] 8.3 Write the author guide (which level to choose, first plugin, permissions, limits, what a reviewer checks) and link it from the custom MCP and adding-an-integration pages, English and German; verify every step of the guide on a clean config folder and `clay check`

## 9. Integration checks

- [x] 9.1 Add a host test for the whole path: folder added, pending, approved through the API, tool called by the fake model, file changed, tool gone
- [x] 9.2 Run all .NET and web test suites, add the CHANGELOG entry, build the Docker image and smoke-test it with the template plugin; verify everything passes and `openspec validate plugin-bundles --strict` is clean

## Workflow follow-up

- Archive the change and sync its specs after review.
- Propose `agent-authored-plugins` afterwards.
