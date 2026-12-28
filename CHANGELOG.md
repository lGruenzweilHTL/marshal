# Changelog

All notable changes to Marshal are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

## [0.4.0] - 2026-12-28

### Added

- Passkeys can be listed and removed on the security page (`GET` and `DELETE /api/v1/auth/local/passkeys`). The last way to sign in cannot be removed.
- Chat: Stop and Copy. A reply goes on when you leave the page, and unsent text is kept per conversation.
- The Inbox and Home update while they are open, and the Inbox badge counts input requests.
- The executor host has `executorHost.memoryLimitMb` (default 4096) and `executorHost.pidsLimit` (default 512) for sandbox containers.

### Changed

- **Breaking behavior:** after a run read untrusted content (mail, web pages, notes, ...), actions on devices ask first: switching through Home Assistant and other MCP tools not marked read-only, music playback, timers, showing artifacts and the confirm-tier printer commands. A risk rule that marks them `safe` does not turn this off. Runs that read nothing untrusted, and event automations that read only their event, behave as before. With Home Assistant 2026.9, state lookups in such a run ask too.
- A recurring task whose run fails keeps its schedule, and you get one notification for the first failure after a success. Before, one failed run ended it for good.
- "Stop all" keeps schedules, future tasks and tasks that wait for you. It stops running tasks and cancels one-time tasks that are due.
- Coding sessions work in their own clone; commits the agent makes itself arrive as one commit on the session's branch.
- Too many wrong passwords block only the password. The sign-in answers `401 auth.invalid_credentials` also for a locked account; `429 auth.locked_out` is gone.
- On touch devices Enter adds a line in the chat. On phones the health banner takes one line.

### Fixed

- Chat: the confirmation bar covered the question it asks about, and a streaming reply pulled the page down while you read back.
- Unsaved changes in the config editor, a memory chunk or the preferences were lost without a question, or although you cancelled it; toggling Pin discarded edits.
- Section links of the configuration page opened Home.
- An approved action could leave its task waiting forever when the browser closed, the tool failed or Marshal restarted.
- A rerun of the installer and `./update.sh` removed `authTokenSecret` from a hand-written MCP server file whose secret has its own name.
- A task you confirmed could get more tools than the confirmation listed.
- With the executor host's container image, the coding sandbox could not write its clone, so no coding session could change a file. The sandbox now runs as the host's user; the repositories and worktrees must belong to that user (uid 1654 in the image).
- A coding session cancelled right after its start could leave its sandbox running, with the API key and network access; so could a single unexpected output line, which also failed the session. The container is now removed however a session ends.
- A named pipe in a coding session's `.marshal/artifacts/` left the session running for ever, and folders the agent locked kept its clone on disk.
- A model timeout while wording a suggestion stopped Marshal.
- An empty `risk:`, `satellites:` or list key in `/config` caused an error on save and could keep Marshal from starting; removing the last rule in the form works now.
- A memory written again after it was closed or replaced is current again and can be found.
- Back restores the scroll position, live updates keep loaded list pages, a dismissed health warning shows again when it comes back, and a stale antiforgery token is renewed.
- The cost view's presets work after a custom range; projects and run details fit on phones; a failed save keeps the secret you typed; expired tokens say so.

### Security

- **Any API token could add a passkey and sign in as admin with it.** Passkeys now need a signed-in browser session. Check the passkey list on the security page and remove any you do not know.
- The coding sandbox could write git hooks and settings that ran on the executor host. It no longer sees the source repository, and the host runs git only with its own configuration. Sandbox containers have no capabilities.
- Error texts of untrusted tools are marked as untrusted and taint the run.
- A mail or web page with hidden instructions could make the model switch devices or start music without asking.
- Approving an MCP tool approves the definition you reviewed, and an approved action does not run when its tool changed in between. Actions of MCP tools that wait during the upgrade must be asked for again.
- RSS full text no longer connects to private addresses.
- Return addresses with control characters are refused after sign-in.
- Updated web packages with known vulnerabilities.

## [0.3.0] - 2026-12-23

### Added

- `install.sh` now ends with a working Marshal: it detects the LAN address, time zone, NVIDIA runtime, free disk, memory and used ports, downloads the Ollama models with progress, starts Marshal, waits until it is healthy, opens every link it prints, runs `marshal check` and prints one summary with the links, the setup code, a token for Home Assistant and every open problem with its fix. Exit code `0` (all works), `2` (runs with open problems), `1` (does not run). `--secrets <folder>` passes secret files to an unattended install.
- The setup wizard is a list of steps you can go back through (`Esc`, or `<` without a terminal) and ends with a review. It tests your answers (Home Assistant: reachable, certificate, token, administrator, MCP integration; model servers; services) and warns without ever blocking. A `localhost` address is changed to `host.docker.internal`.
- Three ways to reach Marshal, asked once: only on the network (Marshal serves HTTPS itself on port 8443), through a domain (the installer adds Caddy) or behind an existing reverse proxy (the installer sets the trusted address from where the proxy runs). Port 8080 stays for Home Assistant and other clients with a token; `notifications.publicUrl` is always set.
- Marshal's own HTTPS certificate: `http.localCertificate` makes a name-constrained root and a server certificate for your names and addresses in `/data/tls`, renews it 30 days before it ends without a restart and includes it in the backup. `marshal tls export` prints the root certificate for your devices.
- Wizard questions for the models (found models as choices, where the embeddings run, a warning without an NVIDIA GPU or with too little disk, `vision` and prices for known Claude models) and for the config editor in the web UI (writable `config/`, shared with your user group).
- A "connect more services" step: 3D printers, SearXNG, FreshRSS, CalDAV, notes, Seerr, Sonarr, Radarr, Jellyfin, GitHub, Proxmox, single sign-on next to the local login, other MCP servers over HTTP and a plugin quickstart. Mail, music, displays, webhooks and the coding executor are listed with a link.
- Running the installer again changes settings: current values are the defaults, only changed keys are patched (comments and web UI edits stay), a backup goes to `backups/` first, and an edited `compose.yaml` is never overwritten (`compose.yaml.new` and the differing lines instead).
- `marshal check` calls every configured model, the embedding model, Home Assistant, MCP servers with an HTTP address and the connected services once and prints one line per check with its fix. Exit code `2` when a check fails.
- `marshal setup-code` creates the one-time code that claims the admin account.
- `marshal init --upgrade`, run by `update.sh`, moves a 0.2.0 install to the new layout without questions.
- `update.sh` also tests the links, runs `marshal check`, prints the setup code when the admin account does not exist yet, and reports open problems. They are warnings: the exit code stays `0` and nothing is rolled back.
- Model option `maxOutputTokens` (default 16,000 for Anthropic). A reply that ends at the limit is marked as cut off in the final event, the history and the web chat.
- Health warnings for models (`model.unreachable`, `model.unauthorized`, `model.missing`), checked about every five minutes with listing requests only, and `ha.mcp_not_exposed_only`.
- Compose files get log rotation (10 MB, 3 files).
- Docs: a page for the installer's questions, security notes for the first login, upgrade notes from 0.2.0, and corrected pages for the quick start, requirements, models, Home Assistant and reverse proxy (English and German).

### Changed

- **Breaking:** creating the first admin account needs a one-time setup code. The installer prints it and a link that carries it (`/setup#code=...`); `marshal setup-code` makes a new one. `setupCode` is a new optional field of the v1 setup request, but a request without the right code is refused with `auth.setup_code_required` or `auth.setup_code_invalid`. An existing account needs no code. The first login through an identity provider still claims the account without one.
- New port `8443`: Marshal serves HTTPS itself when `http.localCertificate` is on. `update.sh` turns it on for a 0.2.0 install without a domain or proxy and publishes `8443` next to `8080`; an install behind a proxy keeps its trust settings, and an edited `compose.yaml` stays (the new layout is written to `compose.yaml.new`).
- **Breaking:** Home Assistant's MCP address is now `/api/mcp/assist`, which serves only the entities you exposed to Assist. `marshal migrate-config` changes a `/api/mcp` address of the server `ha`. Tools of the main address (`homeassistant__call_action`, `config__*`, `automation__*`, ...) are no longer offered; go back on purpose by setting the address in `config/mcp/ha.yaml`, with the risk named in [upgrading](docs/latest/installation/upgrading.md). A Home Assistant without the address (older than 2026.9) gets the main address and a health warning.
- The installer's time zone is always written (Home Assistant's, else the host's). The example config no longer fixes `Europe/Vienna`, no longer lists example satellites, and `marshal init` no longer copies the example tasks, which nothing reads.
- `contextLength` is sent to Ollama as `num_ctx`.
- SQL statements are logged at `Debug` only.
- Docs for reverse proxies in Docker name the right trusted address (the gateway or subnet of the compose network, not `127.0.0.1`).

### Fixed

- A hot-reloaded config file that a writer truncates before writing (most editors, `File.WriteAllText`) is no longer read as an empty file; the previous values stay until the finished content arrives, so a broken save no longer drops them.
- CalDAV requests no longer get lost on a connection the server is closing (seen with Radicale); before, they were repeated after a delay or failed.
- Claude replies were cut off silently at 1,024 tokens.
- Reloading or opening a config editor link to a file (`/system/config/edit/marshal.yaml`) returned 404.
- `ha.url` without `ha.tokenSecret` crashed the start with a stack trace; it is now one error line.
- A timeout while demo data was seeded stopped the host; memories that could not be embedded are added at the next start.
- The web app no longer logs an unhandled error when the browser refuses the service worker (an untrusted certificate).
- The live event stream opens at once instead of after the first event (up to 25 seconds).
- The health warning `http.forwarded_headers_unconfigured` also shows when `http.trustedProxies` or a domain is set, which is when a wrong entry needs it, and names each untrusted address.
- The installer no longer prints "running" while Marshal restarts in a loop, and no longer sends you to an `http://...:8080` address that cannot sign in.

### Security

- Anyone who could reach Marshal before the first admin account existed could claim it, and any request with a made-up `Authorization: Bearer` header skipped the HTTPS and antiforgery checks of the login endpoints, so the account could be claimed over plain HTTP. Claiming needs the setup code now, and every `/api/v1/auth` endpoint checks HTTPS and the antiforgery token.
- With Home Assistant 2026.12, the main MCP address offers administrative tools, and 0.2.0 resolved their calls to "safe", so a lock that was not exposed to Assist could be unlocked without confirmation. Marshal now uses the exposed-only address, and a call that addresses something in a form the resolver does not know (`entity_id`, `device_id`, `area_id`, `floor_id`, `label_id`, `target`, `action`, `service`) needs confirmation. Through the main address, a call without a target needs it too, unless the tool only reads.
- Marshal's own certificate has a name constraint: its root can vouch only for the names and addresses of your install. The private keys in `/data/tls` have mode 600.

## [0.2.0] - 2026-12-22

### Added

- Published image `ghcr.io/lgruenzweilhtl/marshal` (tags `x.y.z`, `x.y`, `latest`) and a release workflow: pushing the `release` branch checks, publishes the image, tags `v<version>`, creates the GitHub Release from the changelog section and deploys the docs.
- Checks on every push to `master` and every pull request (build, all test projects, web tests and build, docs check, script tests, `shellcheck`, Docker build), and gates that fail on a breaking change to a published API version or a docs version that is not the API version.
- Docs for `master` at `/marshal/next/` with an "unreleased" banner; docs versions follow the API version and are frozen automatically from release tags.
- `marshal init` sets up a new instance: a wizard (or `--non-interactive` with an answers file) that writes `config/`, secret files and a `compose.yaml` pinned to the image version, and validates the result.
- `install.sh`, a one-line installer that checks Docker and runs `marshal init` from the image.
- `update.sh` updates an installation to a release: backup, config migration, new image, health check and rollback.
- `marshal backup [--label <name>]` writes a backup that is never pruned; `marshal migrate-config` applies config migrations between two versions while keeping comments.
- `marshal --export-openapi-dir <dir>` exports every API version, and `marshal --print-api-version` prints the newest one.
- Plugins: folders in `/config/plugins/<id>/` with a `plugin.yaml`, a JavaScript file and optional skills add tools to Marshal. Scripts run in a sandbox without file, process or direct network access and reach only the servers the plugin declares. A plugin is inactive until an admin approves its exact files under System > Configuration; any change needs a new approval.
- `/config/plugins.yaml` with server URLs, secret names and settings of plugins, editable in the config editor.
- `marshal plugins validate <dir>` checks a plugin folder without starting Marshal.
- Health warnings `plugin.pending`, `plugin.invalid` and `plugin.tools_rejected`.
- Templates for a plugin and for a container plugin (a small MCP server) in `templates/`.

### Changed

- `deploy/docker-compose.yml` uses the published image instead of building from source (the build stays as a commented alternative).
- The Proxmox integration is now a plugin that is part of Marshal. Its configuration, tools and tiers are unchanged and it needs no approval.
- Messages of rejected skills name the full path (`skills/<name>/SKILL.md`).
- YAML files in `/config` nested deeper than 100 levels are rejected.
- The webhook rate limit is released when the host stops. Limit and responses are unchanged.
- API tests start from a database migrated once per run, and stopped test hosts no longer stay in memory.
- **Breaking:** forwarded headers (`X-Forwarded-For`, `-Proto`, `-Host`) are trusted only from loopback and from the new `http.trustedProxies` (addresses or CIDR ranges). A reverse proxy in another container or on another host needs an entry, or login fails with `auth.https_required`. The health warning `http.forwarded_headers_unconfigured` names the proxy's address once such a request arrives.
- **Breaking:** anonymous `GET /health` returns only the status, with the same HTTP codes. Checks and warnings are at `GET /api/v1/system/health`.
- Error responses name their cause: empty 400, 401, 403, 405 and 415 answers get coded problem bodies, bad request bodies return 400 or 413 instead of 500, and antiforgery, OIDC and passkey failures have their own codes (`auth.antiforgery_token_missing`, `_cookie_insecure`, `_cookie_missing`, `_invalid`, `auth.passkey_failed`; OIDC `cookie_blocked`, `access_denied`, `provider_error`).
- Startup errors in `marshal.yaml` name the config key without a stack trace or the value. New health warnings for a missing login provider and a missing `fast` or `standard` model.
- Integration errors tell timeout, unreachable, rejected credentials and non-JSON answers apart (Home Assistant, Moonraker, SearXNG, CalDAV, mail, FreshRSS, GitHub, Seerr, Sonarr, Radarr, git notes, executor host). Git errors no longer show credentials from the remote URL.
- The setup page asks for passwords of at least 12 characters. `npm run dev` serves https.

### Security

- Local login is rate limited per IP address (`429 auth.rate_limited` with `Retry-After`); locked accounts get `429 auth.locked_out`. Unknown user names take as long as known ones.
- Signed-in sessions re-check the user, lockout and roles every 30 seconds and end when they no longer hold.
- YamlDotNet 18.1.2 fixes a stack exhaustion through recursive node hashing (GHSA-r5w3-c3gf-w53h).

### Fixed

- The docs stylesheet link no longer returns 404 on the published site.
- The web app reconnects live events after a lost connection and shows when it is offline, reloads once on a stale code chunk, and shows stream errors, failed loads and failed printer controls instead of hiding them.
- Tool timeouts and unavailable tools have their own codes (`tool.timeout`, `tool.unavailable`); only transport errors drop an MCP connection.
- Audit writes after an approved action no longer turn a successful action into an error, and MCP and widget runs always complete.
- Memory edits with `validTo` before `validFrom` are refused before anything is written.

## [0.1.0] - 2026-12-17

First tagged release. The configuration format can still change between `0.x` versions; breaking changes are listed here.

### Added

- Core agent: tool-calling loop, tool registry, risk engine and guard with tiers, model routing, context builder, sessions, run recording and OpenTelemetry export.
- Versioned conversation API with streaming turns, health endpoints and an OpenAPI document per version.
- Authentication: local accounts with passkeys and passwords, OpenID Connect login, role scopes, machine tokens and a write-only secret store.
- Vue web app: streaming chat, runs and cost, dashboard, security, secrets, preferences and a read-only config view for admins, redesigned on 2026-10-08.
- Home Assistant custom component that makes Marshal an Assist conversation agent with streaming replies.
- Home Assistant integration: registry and state cache, target resolution for risk rules, area context, timers, places, energy statistics and location reminders.
- Extensibility: hot-reloaded MCP server catalog, skills, agent templates and `agent.delegate` subagents. MCP tools can be marked untrusted per tool.
- Memory: chunk store with hybrid keyword and vector retrieval, versions and edges, project activation, consolidation and a memory view.
- Background work: durable tasks, scheduler, event bus, trigger matcher, deliveries, notifications, approval queue, follow-ups, system jobs and the daily briefing.
- Integrations: Moonraker printers with print babysitting, IMAP mail without any send path, FreshRSS, git-backed notes, Seerr with read-only Sonarr and Radarr, Music Assistant, read-only Proxmox VE and read-only GitHub.
- Webhook ingest with Uptime Kuma and Proxmox normalizers.
- Artifacts: per-owner artifact store, web viewer, code highlighting, 3D model rendering and `artifacts.inspect`.
- Display surfaces: show artifacts on the display nearest the satellite.
- Chat history: web conversations rest after the idle time instead of closing and can be continued at any time. `GET /api/v1/conversations` lists them, and the web chat shows voice conversations read-only. Background results of a handoff appear in the conversation they came from.
- Visible reasoning: per-model `reasoning: off|low|medium|high`, `reasoning` and `tool` stream events for the web UI, a reasoning block and tool timeline in the chat, and reasoning in the run detail. Voice turns never reason.
- Demo mode (`demo.enabled`): simulated Home Assistant, printer, mail, FreshRSS and notes for unconfigured integrations, seeded sample history, `marshal demo reset` and `marshal demo seed`, and a "Demo" badge.
- AI tasks: Home Assistant's `ai_task.generate_data` runs through Marshal. `POST /api/v1/ai-tasks` with the `aitasks:write` scope, a built-in `ai_task` template, image attachments that taint the run, structured output validated against the requested schema, and the session source `automation`. Confirm-tier calls go to the approval queue and run on approval.
- MCP protocol revision 2026-07-28 with fallback to 2025-11-25 and 2025-06-18, and `ttlMs` on tool lists.
- MCP tool pinning (`pinTools`): new or changed tools stay hidden until an admin approves them in the config view.
- MCP input requests (elicitation) answered only in the web UI, and MCP server tasks that resume a waiting Marshal task.
- Health warnings: `GET /api/v1/system/health`, a banner on every web page, the `health` live topic and the `system.health` tool, used by the example briefing.
- Tool retrieval by namespace (`tools.core`, `tools.retrieval.*`, MCP `description`) and `agent.find_tools`.
- Marshal as an MCP server at `/mcp` (streamable HTTP, stateless) for Claude Code, VS Code and other MCP clients: scopes `mcp:read` (memory, notes and task read tools) and `mcp:write` (also `tasks_create` and `ask_marshal`). Calls run through the guard as recorded runs and count against the daily cost cap; confirm-tier actions go to the approval queue.
- Chat widgets and MCP apps: printer and music widgets below replies in the web chat (live state, controls as recorded `widget:*` runs, confirm-tier controls behind a dialog), and MCP Apps UIs of servers with `apps: true` in a sandboxed iframe. Apps call only their own server's tools, as `app:<server>/<tool>` runs; confirm-tier calls are denied. The SPA CSP allows frames from Marshal's own origin only.
- Ratings and evals: thumbs up and down on chat replies and in the run detail, a rating filter in the runs list, and the "help Marshal learn" preference (off by default). With it on, rated runs become eval cases; admins can save any run as a case. The admin evals view replays cases against a candidate model per tier, template or base prompt without executing tools, compares tool calls and replies (pass, changed, diverged, failed) with an optional judge model, and reports totals and cost. Context steps now store the turn-level context text.
- Quarantined extraction: `agent.extract` answers one typed question about a mail, RSS article or note through a tool-less `fast` tier model, so the content never reaches the main model. Typed answers (yes/no, numbers, dates, enum values) do not taint the run; `text` answers do. Agent tasks have a frozen tool policy (`tools` argument on `tasks.create` and `tasks.watch`, editable only in the task view), enforced by the visibility filter and the guard (`tool.outside_policy`).
- Web search through a self-hosted SearXNG (`web.searxng`): `web.search` returns titles, snippets, URLs and domains without opening any page and taints the run with `web`; `web.answer` gives only the snippets to the quarantined extractor, so typed answers stay untainted. `agent.extract` accepts `web:<result id>` references for one hour. Queries are safe in every run; the guide states that query text reaches the configured engines.
- CalDAV calendars (`calendar.caldav.accounts`) next to the Home Assistant calendars, for Nextcloud, Radicale, Baïkal, Fastmail and iCloud: discovery from the DAV URL, ids `caldav:<account>/<calendar>`, organizer and attendees with their answers, recurrence expansion, and `scope: occurrence | series` on `calendar.update_event`. A failing account raises a health warning and leaves the other calendars working. `calendar.find_free_time` finds free slots across all calendars without tainting the run. Every `pollMinutes` Marshal publishes trusted, id-only `calendar.event_created`, `event_updated`, `event_removed` and `invitation` events for watches. Demo mode simulates a CalDAV work calendar with an invitation.
- Memory valid time: chunks and versions carry `validFrom` and `validTo`; updates and supersedes close the previous fact. Automatic retrieval skips closed chunks, and `memory.recall` with `asOf` searches what was true at a past time, including earlier versions. The memory view edits valid time, filters closed chunks and shows valid times in the history.
- Idle-time memory jobs after the nightly consolidation: contradiction and duplicate proposals (`memory.duplicateThreshold`) that you accept or dismiss in the audit, and project summaries added to the context of active projects.
- Task preparation (`prepare: { before, goal }` on cron tasks): a preparation run up to 12 hours before each scheduled run collects notes the main run reads; the example briefing prepares appointments and the RSS digest at 03:00.
- Proactive suggestions (with "help Marshal learn" on): detectors `window_rain`, `energy_anomaly`, `print_done_away` and `maintenance_counter` propose things in the Inbox or as push with Accept and Dismiss. An acceptance estimate per detector decides between dropping, Inbox and push; proposed actions are frozen and run through the guard on Accept. Mute and reset detectors in Preferences (`suggestions.*`). `printers[].powerEntity` lets `print_done_away` offer to switch the printer off.
- Skill proposals: a nightly job (`maintenance.skillProposalSchedule`) finds workflows you repeat and drafts a `SKILL.md`, with a diff against a same-name skill. Preview, download or dismiss them in the Inbox; Marshal never writes to `/config`.
- Maintenance by usage (`maintenance.items`): items counted in printer hours, filament meters or a Home Assistant counter, "soon" and "due" notifications, `maintenance.status` and `maintenance.done`, and a Home widget with a confirmed "done".
- `telemetry.captureContent`: opt-in content on spans, redacted like run recording.
- Spoken fillers before slow tools in voice turns (`voice.fillerThresholdMs`).
- Time to first delta per run, a voice timeline in the run detail and "slowest first words" sorting in the runs list.
- Screenshot sweep (`npm run screenshots`) over every web route at phone and desktop width, with layout checks.
- Docker image, compose file, example `/config` files and clean startup failure messages that list every configuration problem.
- Config editor for admins: forms and raw text for the files under `/config`, with validation before saving, change history and conflict detection. Needs a writable `/config` mount; comments and formatting are kept.
- Token scope groups (`stats`, `tasks`, `mcp`, `hooks`) and the `home-assistant` preset, which expand to single scopes when a token is created.
- `GET /api/v1/stats` and `/api/v1/stats/schedule` with costs, open items and task run times for Home Assistant sensors, limited by the `stats:*` scopes.
- Memory graph with zoom, pan, type filters and project backdrops, and a local graph in the chunk editor (`GET /api/v1/memory/chunks/{id}/graph`).
- Documentation site built with Clay from `docs/`, in Marshal's visual style, with the API v1 reference and request cells generated from the OpenAPI document; deployed to GitHub Pages.

### Changed

- **Breaking:** `/api/v1/events` checks a scope per topic for API tokens. Tokens without the topic's scope get 403.
- Costs are counted per UTC day and month.
- The Home Assistant custom component moved to its own repository, [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha).
- The OpenAPI document names each operation by its route below `/api/v1` (the former summary is its description) and declares the `apiToken` and `session` security schemes with each operation's requirements.
- Traces follow the OpenTelemetry GenAI semantic conventions (version 1.41) and are emitted while a run executes. Model and embedding calls get `chat` and `embeddings` spans, and MCP requests carry the trace context. Rename dashboards and queries: `marshal.run` is now `invoke_agent`, `marshal.model_call` is now `chat`, and `marshal.tool_call` is now `execute_tool`. The step spans `marshal.context` and `marshal.reply` are gone; with `telemetry.captureContent: true`, the input and reply are attributes of `invoke_agent`. Step attributes moved to convention names (`marshal.model` and `marshal.tier` to `gen_ai.request.model`, `marshal.tokens_in` and `marshal.tokens_out` to `gen_ai.usage.input_tokens` and `gen_ai.usage.output_tokens`).
- Startup failures list each problem with its file and key instead of failing on the first one.
- Web UI alignment pass: the chat composer's text line and send button share one centre, and controls in one row share the control heights.
- Reply steps are recorded in full, so the chat history shows the whole reply.
- The system prompt orders context contributors by stability (`static`, `session`, `turn`) before their order value, so provider prompt caches keep a longer prefix.

[Unreleased]: https://github.com/lGruenzweilHTL/marshal/compare/v0.4.0...master
[0.4.0]: https://github.com/lGruenzweilHTL/marshal/releases/tag/v0.4.0
[0.3.0]: https://github.com/lGruenzweilHTL/marshal/releases/tag/v0.3.0
[0.2.0]: https://github.com/lGruenzweilHTL/marshal/releases/tag/v0.2.0
[0.1.0]: https://github.com/lGruenzweilHTL/marshal/releases/tag/v0.1.0
