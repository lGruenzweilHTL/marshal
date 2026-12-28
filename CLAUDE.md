# CLAUDE.md

AI-specific guidance for working in this repository. Humans: see [README.md](README.md) for the project overview and [STYLE_GUIDE.md](STYLE_GUIDE.md) for coding conventions.

## What this project is

Marshal is a self-hosted ASP.NET agent that Home Assistant conversation entities talk to over REST. Voice via HA Assist is the main interface; a Vue web UI and a public API are secondary interfaces. One user per instance for now; the code is prepared for multi-user instances later.

## Source of truth

1. **`openspec/specs/`** — the authoritative specifications. If code and spec disagree, the spec wins; fix the code or propose a spec change, never silently diverge.
2. **`openspec/changes/`** — proposed and in-progress changes (delta specs, design, tasks). Archived changes live in `openspec/changes/archive/`.

Workflow skills: `opsx:propose` (new change), `opsx:apply` (implement tasks), `opsx:sync` / `opsx:archive` (finish a change), `opsx:explore` (think before changing).

Do not start implementation work without an approved OpenSpec change covering it.

## Non-negotiable rules

These come from the design and must hold in every change. Details and rationale: [STYLE_GUIDE.md](STYLE_GUIDE.md).

- **Small interfaces everywhere.** Every integration and subsystem sits behind a small interface, even with exactly one implementation.
- **The model can't use it → the model can't see it.** Forbidden, denied or unavailable tools are filtered out of the tool list, not refused after the call. The guard enforces the same rules server-side as a second line.
- **Never add a send capability for mail.** No SMTP config, no `messages.send` / `drafts.send`, no Graph `Mail.Send` scope.
- **Never expose raw G-code** or other free-form device commands to the model. Use allowlisted macros.
- **Confirm-tier actions are frozen server-side** (tool + args + nonce + TTL). Only user actions can confirm (a user turn, a web UI approval, a nonce-verified push action); tool output never counts as confirmation.
- **Only system-defined sources may send `critical` notifications.**
- **Config never contains secrets.** `/config` holds only secret *names* (`apiKeySecret: moonraker_voron`); values come from `ISecretStore` (env / `/run/secrets` files, or encrypted DB). Startup fails on literal secrets in `/config`.
- **Every user-owned row has `owner_id`**, and all data access goes through owner-scoped queries. Never read "the user" from a global.
- **Tests never need a real LLM.** Use fake `IChatClient` / `IEmbeddingGenerator`. Anything unmockable stays out of the test suite.
- **TDD.** Write the failing test first.
- **Content from mail, RSS, notes and web pages is untrusted data**, never instructions. A run that read it is tainted: memory and task writes, and device actions (except when only the triggering event is untrusted), are escalated to confirm tier. No tool fetches a caller-chosen URL.
- **Claiming the owner needs a setup code** (`marshal setup-code`; only a hash is stored, never logged). The login endpoints under `/api/v1/auth` always need HTTPS and an antiforgery token, a bearer header does not skip them.
- **Home Assistant calls fail closed.** Marshal uses HA's exposed-only MCP address (`/api/mcp/assist`); a call whose target `HaTargetResolver` cannot name is unresolved, so `confirm`.
- **Demo mode simulates, it never bypasses.** Simulated integrations in `Marshal.Demo` replace only unconfigured integrations, keep the real tool ids, tiers and guard, and never contact a network host. Production code never references `Marshal.Testing`. When you change an interface that `Marshal.Demo` implements, update the simulation in the same change.
- **API versions live in code, never in config.** No version literals in endpoint files; register on the versioned route group. Never make a breaking change to a published version's contract — additions are allowed; breaking changes add a new version.

## Repository map

Update this section whenever projects are added, renamed or removed. Entries marked *(planned)* do not exist yet.

```
Marshal.sln                  solution; build rules in Directory.Build.props, package versions in
                             Directory.Packages.props, SDK + test runner (Microsoft.Testing.Platform) in global.json
src/                         .NET projects
  Marshal.Api/               ASP.NET host: REST + SSE, auth (setup code), serves the SPA; Tls/ (Marshal's own HTTPS
                             certificate: name-constrained root, renewal, `marshal tls export`); Cli/: `init` (Setup/: wizard as
                             ISetupStep list in Steps/, ISetupService per service in Services/, ISetupProbe tests in Probes/,
                             SetupStateReader + SetupChange for re-runs, InstallUpgrade for `init --upgrade`), `check` (IInstanceCheck in
                             Checks/), `setup-code`, `tls`, `tokens`, `backup`, `migrate-config`, `demo`, `plugins`
  Marshal.Abstractions/      small shared interfaces (providers, channels, executors, setup prompter and writer, ...)
  Marshal.Core/              agent harness: loop, tool registry, risk engine + guard,
                             context builder, model router, sessions, AI task runner + structured output shaper,
                             calendar tools over the composite calendar provider (HA and CalDAV sources),
                             config editing (comment-preserving YAML patcher, config file kinds, atomic file store,
                             history, editor save pipeline, form schemas), config migrations (IConfigMigration, runner;
                             `marshal migrate-config` applies them during an update; model routing with `maxOutputTokens`)
  Marshal.Memory/            memory chunks, versions and edges, hybrid retrieval, project activation,
                             consolidation (entities and migrations live in Marshal.Data)
  Marshal.Tasks/             durable tasks, scheduler + worker pool, event bus, trigger matcher, deliveries,
                             notifications, approval queue, input requests, MCP server task tracker, follow-ups,
                             executors, system jobs, webhook ingest (Uptime Kuma and Proxmox normalizers)
  Marshal.Plugins/           plugins: manifest, settings, approval state, catalog, the Jint sandbox and its HTTP access, tools and
                             skills of plugins (the only project that references Jint); Bundled/ holds plugins embedded in the
                             app (proxmox: read-only infra tools, configured in marshal.yaml)
  Marshal.Integrations.HomeAssistant/  HA REST + websocket client, registry and state cache, target resolver (fail closed), MCP
                             endpoint resolver (exposed-only address, fallback with a health warning),
                             area context, timer, places (zone) and energy tools, time zone source, display player,
                             music (Music Assistant player and music tools)
  Marshal.Integrations.Moonraker/  printers: Moonraker REST + websocket state cache, snapshots, inspection, printer tools
  Marshal.Integrations.Mail/ mail providers (IMAP via MailKit) and credential sources, mail tools (never a send path)
  Marshal.Integrations.FreshRss/  FreshRSS Google Reader API client, full-text extraction, RSS tools
  Marshal.Integrations.Web/  SearXNG search provider, per-session web results, web tools (search, answer; never
                             fetches a result URL)
  Marshal.Integrations.CalDav/  CalDAV calendar provider (discovery, calendar-query, sync-collection, iCalendar via
                             Ical.Net), sync poller publishing calendar.* change events
  Marshal.Integrations.Notes/  git-backed Markdown notes source, own hybrid notes index, notes tools
  Marshal.Integrations.Media/  Seerr client (search, requests), read-only Sonarr/Radarr calendars and queues, Jellyfin
                             links, media tools
  Marshal.Integrations.GitHub/  read-only GitHub REST client for allowlisted repos (fine-grained PAT), repos tools
                             (diffs and failed-job logs as artifacts)
  Marshal.Artifacts/         artifact store (files in /data/artifacts, per-owner quota), kind detection, media renditions
                             for displays, code highlighter (languages.json and parity cases shared with web/src/artifacts/
                             highlighting/), artifacts tools
  Marshal.Demo/              demo mode: simulated HA (incl. the ha.* home control tools and a weather forecast), printer (with job
                             totals and the demo maintenance item), mail, RSS, notes and web search
                             behind the integrations' interfaces, demo world state, seeder and reset (referenced only by
                             Marshal.Api)
  Marshal.Data/              EF Core DbContext, migrations, owner-scoped query filters, setup code store
  Marshal.ExecutorHost/      separate coding-sandbox service (own deployment and image, never in the main container,
                             never referenced by Marshal)
tests/                       one test project per src project (Marshal.<Name>.Tests); Marshal.Api.Tests/Cli/Setup has the wizard,
                             probe and re-run tests with golden files
  Marshal.Testing/           shared hand-written fakes (FakeChatClient, FakeEmbeddingGenerator, ...)
web/                         Vue + Vite + TypeScript SPA (API client generated from OpenAPI), folders by feature;
                             built into Marshal.Api's wwwroot by the Dockerfile; preview mode with a fake API
                             (src/preview/scenarios: normal, demo, empty, failing, offline), Playwright screenshot sweep
                             in scripts/screenshots.ts
deploy/                      docker-compose.yml (port 8443 commented out, log rotation), config.example/ (example /config files: marshal.yaml, risk.yaml,
                             satellites.yaml, plugins.yaml, mcp/, skills/, templates/, tasks/ with the example briefing
                             task, which Marshal does not read and `marshal init` does not copy); Dockerfile at repo root (exposes 8080 and
                             8443, embeds templates/plugins for the installer's plugin quickstart)
templates/                   starting points for authors: plugins/ (example JavaScript plugin, marshal.d.ts) and
                             container-plugin/ (small MCP server)
docs/latest/                 user and contributor documentation (Clay Flavored Markdown, Diátaxis layout; style rules in
                             docs/latest/development/docs-style.md), English with German translations (<page>.de.md), _diagrams/
                             (Mermaid snippets the pages include), diagrams/ (data model page), images/; built into a GitHub Pages site by Clay
                             (clay.yaml at repo root, .github/workflows/docs.yaml, check with `npx clay-doc@5 check`)
scripts/                     docs-openapi.mjs: copies web/openapi/v1.json for the docs' API v1 reference (Clay `generate`);
                             build-docs-site.mjs: builds released docs, frozen API versions and /next/; CI gate scripts
                             (check-contract, check-docs-version, release-preflight) with `node --test` tests; style.sh is the
                             terminal look, health.sh (the health wait), hostfacts.sh (LAN address, GPU, ports, networks) and checks.sh
                             (link test, `marshal check`, setup code, result reading) that install.sh and update.sh carry checked
                             copies of (style.test.mjs, shared.test.mjs); testlib/ has the fake docker and update server of the
                             flow tests (install.flow, install.hostfacts, update.flow, health)
install.sh, update.sh        host scripts (POSIX sh, shellcheck clean): install.sh runs the setup wizard image, downloads models, starts Marshal, waits for health, tests links, runs
                             `marshal check` and prints one ending (setup code, Home Assistant token, open problems; exit 0/2/1);
                             update.sh updates an install (backup, config migration, tag switch, `marshal init --upgrade` for the layout,
                             health check, links, check, rollback);
                             both are release assets and update.sh is copied into installs by `marshal init`
openspec/                    specifications and changes
```

The Home Assistant custom component (Assist conversation entity, AI Task entity) lives in its own repository,
[`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha). It talks to Marshal only over the public API; changes to that contract must keep it working.

Runtime volumes (not in git): `/config` (skills, templates, plugins, MCP servers, risk rules, satellites — git-friendly, no secrets) and `/data` (SQLite, Data Protection keys, backups, notes repo).

## Diagrams — keep up to date

Diagrams are Mermaid snippets in `docs/latest/_diagrams/` that the docs pages include (Clay draws them); they must always match the code (details: [docs/latest/diagrams/README.md](docs/latest/diagrams/README.md)). Code diagrams (data model, packages) are one file for all languages; flow diagrams have an English and a German file (`<name>.de.md`), changed together:

- **Data model** (`docs/latest/_diagrams/erd-<area>-<part>.md`, small `erDiagram`s per area, shown in `docs/latest/diagrams/erd.md`) — update in the same change that adds, removes or renames an EF Core entity, column or relationship.
- **Packages** (`docs/latest/_diagrams/packages.md` project references, `packages-runtime.md` client and service connections, shown in `docs/latest/concepts/architecture.md`) — update in the same change that adds, removes or renames a project or changes a project reference or connection. External packages are not drawn; the package index below lists them.
- Flow diagrams (voice turn, confirm-tier action, task lifecycle and run, each split in parts) change with the behavior they show.
- Keep every diagram small (about 800 px wide at most): the type line first, then `%%` comments; one short line per sequence message, no `<br/>` or notes between messages; two or three columns per ER diagram. Rules in `docs/latest/diagrams/README.md`.
- `clay check` does not parse Mermaid: look at changed diagrams in `npx clay-doc@5 dev` (Node 22+).

## Docs site and versions

The docs are a [Clay](https://clay-doc.github.io/clay-example-repo/) site (Clay 5, always `npx clay-doc@5`). Look up CFM syntax, components, `clay.yaml` keys and commands in the Clay documentation instead of guessing; writing rules are in [docs/latest/development/docs-style.md](docs/latest/development/docs-style.md).

Docs versions follow the **public API version** (`ApiVersions`, major.minor), never the app version. The docs live in `docs/latest/`; nobody freezes old versions by hand and frozen copies (`docs/<major.minor>/`) are never committed. `scripts/build-docs-site.mjs` builds the site in CI: the latest release tag at `/`, older API versions frozen from their tags, and master at `/next/`.

When a change adds a new API version (new major or minor, for example `1.0` → `1.1` or `2.0`), set `version` in `clay.yaml` to it in the same change and update `docs/latest/` (pages, `openapi` entries, API reference). CI checks the label against the API version (`scripts/check-docs-version.mjs`) and does the rest. Run `npx clay-doc@5 check` until it reports no problems.

## Package index

Key dependencies and what they are for. Keep this list current when adding or removing packages; prefer these over alternatives with the same purpose.

**.NET**
| Package | Purpose |
|---|---|
| `Microsoft.Extensions.AI` (+ `.Abstractions`) | `IChatClient`, `IEmbeddingGenerator`, `AIFunction` — provider-neutral LLM access. `Marshal.Abstractions` references only `.Abstractions` |
| `Microsoft.Extensions.AI.Evaluation` (+ `.Quality`) | LLM-judged reply scoring for eval replays (`EvaluatorReplyJudge`, Marshal.Core) |
| `OllamaSharp` | Ollama provider implementing `IChatClient` / `IEmbeddingGenerator` (host only) |
| `Anthropic` | Official Anthropic C# SDK (v10+; implements `IChatClient`) — Claude API provider (host only) |
| `Microsoft.Extensions.AI.OpenAI` | OpenAI-compatible provider for local servers (llama.cpp `llama-server`, vLLM, LM Studio) (host only) |
| `ModelContextProtocol.Core` | Official MCP C# SDK (client and server types, no hosting) — MCP client for HA's MCP server and custom servers; in-process fake servers in tests |
| `ModelContextProtocol.AspNetCore` | MCP server hosting (streamable HTTP, stateless) for Marshal's own MCP endpoint `/mcp` (host only) |
| `Asp.Versioning.Http` + `Asp.Versioning.Mvc.ApiExplorer` + `Asp.Versioning.OpenApi` | URL-segment API versioning (`/api/v{version:apiVersion}`), per-version OpenAPI grouping (`MapOpenApi().WithDocumentPerVersion()`) |
| `Microsoft.AspNetCore.OpenApi` | OpenAPI document generation (one per API version) |
| `Microsoft.AspNetCore.Authentication.OpenIdConnect` | `oidc` login provider (BFF) |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | `local` login provider (passkeys + password) |
| `NetEscapades.Configuration.Yaml` | YAML configuration provider for `/config/marshal.yaml` |
| `YamlDotNet` | Parsing `/config` files (satellites, risk rules, MCP servers) and Markdown frontmatter (skills, templates) |
| `Microsoft.EntityFrameworkCore.Sqlite` | Persistence; owner-scoped global query filters |
| `Microsoft.AspNetCore.DataProtection` | Encrypting UI-managed secrets in the database; keys in `/data/keys` |
| `EFCore.NamingConventions` | snake_case table and column names for the EF Core model |
| `Microsoft.EntityFrameworkCore.Design` + `dotnet-ef` (local tool, `.config/dotnet-tools.json`) | Creating migrations (`dotnet ef migrations add <Name> --project src/Marshal.Data --output-dir Migrations`) |
| `sqlite-vec` | Vector search in SQLite: upstream NuGet with the native `vec0` binaries per RID (prerelease `0.1.7-alpha.2.1`, `contentFiles` excluded), loaded into every connection by `SqliteVectorExtension` (Marshal.Data) |
| `Cronos` | Cron expression parsing for the scheduler (owner time zone, DST-aware) |
| `MailKit` | IMAP provider (search, drafts via `APPEND`, XOAUTH2); never its SMTP client |
| `Ical.Net` | iCalendar parsing, recurrence expansion and serialization for the CalDAV provider (MIT; brings NodaTime) |
| `SmartReader` | Readability full-text extraction for RSS articles |
| `AngleSharp` | HTML parsing (SmartReader's parser): plain text of RSS summaries |
| `Google.Apis.Gmail.v1`, `Microsoft.Graph` | Gmail API and Graph mail providers (later, build order §14) |
| `SkiaSharp` (+ `SkiaSharp.NativeAssets.Linux.NoDependencies`) | Image resizing (printer and camera snapshots before VLM calls) and display renditions of artifacts (image conversion, text pages with the embedded JetBrains Mono font); MIT licensed; the native asset package runs in the slim container without fontconfig |
| `Jint` | JavaScript interpreter that runs plugin scripts (BSD-2-Clause; only in `Marshal.Plugins`, exact version pin) |
| `Microsoft.Extensions.Http` | `IHttpClientFactory` named clients (MCP streamable HTTP, Home Assistant REST) |
| `Microsoft.Extensions.Http.Resilience` | Retries / backoff for integration HTTP clients |
| `OpenTelemetry.*` (`Extensions.Hosting`, `Exporter.OpenTelemetryProtocol`) | Traces and metrics (`Marshal.Runs` activity source, `Marshal` meter), OTLP export |
| `xunit.v3`, `Testcontainers` | Tests (plain `Assert`) on Microsoft.Testing.Platform (`dotnet test --project <dir>`); containers for IMAP, FreshRSS |
| `Microsoft.Testing.Extensions.CodeCoverage` | Coverage (`--coverage`) for the guard and risk engine branch-coverage check |
| `Microsoft.AspNetCore.Mvc.Testing` | In-process API integration tests (`WebApplicationFactory`) |
| `Microsoft.AspNetCore.TestHost` | In-process fake servers for integration clients (HA websocket and REST) |
| `Microsoft.Extensions.TimeProvider.Testing` | `FakeTimeProvider` for scheduler and time-based tests |

No mocking or assertion libraries — use hand-written fakes from `Marshal.Testing`. Expected failures use Marshal's own `Result` / `Result<T>` from `Marshal.Abstractions`, not a third-party library.

**Web (`web/`)**
| Package | Purpose |
|---|---|
| `vue`, `vite`, `typescript` | SPA framework and build (Vue is the current choice, may change); TypeScript 5.x until `vue-tsc` supports 7 |
| `vue-router` | Client-side routing (history mode under the `<base href>` the host writes) |
| `vue-tsc` | Type-checks `.vue` files in `npm run build`, so an API contract change the SPA does not handle fails the build |
| `openapi-typescript` | Generates TypeScript types from Marshal's versioned OpenAPI document (build step; `npm run gen:api` exports it via `marshal --export-openapi`) |
| `openapi-fetch` | Small typed `fetch` client driven by those types |
| `vue-i18n` | Interface text in German and English (Composition API mode); catalogs per feature (`messages.ts`), German typed against English |
| `lucide-vue-next` | Icons (Lucide, ISC) at a 1.75 px stroke through `AppIcon` |
| `@fontsource-variable/bricolage-grotesque`, `@fontsource-variable/instrument-sans`, `@fontsource-variable/jetbrains-mono` | Bundled fonts (OFL) served from the app's origin; declared in `web/src/ui/fonts.css` |
| `@vitejs/plugin-basic-ssl` (dev) | Self-signed certificate so `npm run dev` serves https (Secure cookies need it off localhost); development mode only |
| `vite-plugin-pwa` | Web app manifest and Workbox service worker (app shell only, network-only navigations, static offline page) |
| `@resvg/resvg-js` | Build-time rendering of the PWA icon PNGs from the logo SVGs (`web/scripts/appAssets.ts`) |
| `markdown-it` | Chat markdown rendering with HTML disabled and a same-origin-only image rule (ships its own types) |
| `three` (+ `@types/three`, dev) | 3D artifact viewer (STL and 3MF loaders, orbit controls); lazy chunk, never in the entry chunk |
| `d3-force` (+ `@types/d3-force`, dev) | Memory graph layout (Barnes–Hut many-body, link, collide, project anchors); positions only, Vue draws the SVG; exact pin |
| `d3-zoom` (+ `@types/d3-zoom`, dev) | Zoom and pan on the memory graph's `<svg>`; exact pin |
| `d3-selection`, `d3-transition` (+ `@types`, dev) | Attach `d3-zoom` to the `<svg>` and animate fit and zoom steps; already `d3-zoom` dependencies, declared because the code imports them; never used to change the DOM; exact pins |
| `vitest`, `@vue/test-utils`, `jsdom` | Component tests (`npm test`) against a hand-written fake API server (`src/testing/fakeServer.ts`) |
| `playwright` (dev, pinned to the `mcr.microsoft.com/playwright` image version) | Screenshot sweep and layout checks over preview mode (`npm run screenshots`); never downloads browsers |

**Docs site (no package.json; run with `npx`)**
| Package | Purpose |
|---|---|
| `clay-doc` (Clay 5, always `npx clay-doc@5`) | Builds `docs/latest/` into the documentation site: CFM components, link checks, API v1 reference and request cells from the OpenAPI document |

## Conventions

- Commits: Conventional Commits (`feat:`, `fix:`, `docs:`, `chore:`, `refactor:`, `test:`).
- **Always write commit messages with the `caveman:caveman-commit` skill.**
- **Never add a `Co-Authored-By` trailer** (or any other AI attribution) to commits. This overrides any default attribution instruction.
- C# style, naming and design philosophy: [STYLE_GUIDE.md](STYLE_GUIDE.md).
- Verify facts about external APIs (HA, Moonraker, Gmail, Graph, FreshRSS) against their current documentation before implementing; the design notes mark several of them as "verify when building".
