# Tasks

Groups 1 to 3 change Marshal itself and can be merged one by one. Every group ends with its tests passing and `npx clay-doc@5 check` clean where docs change.

## 1. Security

- [x] 1.1 Run a current Home Assistant and the oldest supported one (2026.9) in throwaway containers with an exposed light, a hidden lock and a script; record in design.md D4 the tools and arguments of `/api/mcp` and `/api/mcp/assist`, the answer of the older version, and whether 0.2.0 unlocks the hidden lock without confirmation
- [x] 1.2 Write failing tests: `HaTargetResolver` for every unknown target form, untargeted calls through both addresses, the read-only list; `HaMcpEndpointResolver` with a fake server (address present, 404, server down)
- [x] 1.3 Implement `IMcpEndpointResolver`/`HaMcpEndpointResolver`, the resolver change and the health warning; switch the example config to `/api/mcp/assist`
- [x] 1.4 Write failing tests for the config migration to 0.3.0 (main address changed, comment kept, other addresses untouched, second run changes nothing), then implement it
- [x] 1.5 Write failing API tests: claim without, with a wrong, an old and the right code; rate limit; bearer header over HTTP on every `/api/v1/auth` endpoint; OIDC claim unchanged; code never logged
- [x] 1.6 Implement the setup code (hash column and migration, `marshal setup-code`, optional `setupCode` field, startup log line) and the antiforgery change; export the OpenAPI document and verify `scripts/check-contract.mjs` passes
- [x] 1.7 Write failing component tests, then add the setup code to the setup page (field, fragment read and removed, both error texts, German and English) and hide passkeys on IP addresses
- [x] 1.8 Update the data model diagram, the risk rule and Home Assistant guides, and the authentication docs (English and German)

## 2. HTTPS in Marshal

- [x] 2.1 Write failing tests for `LocalCertificateStore` with a fake clock: names and addresses, name constraints, file modes, reuse after restart, renewal 30 days before the end, changed names
- [x] 2.2 Implement `ILocalCertificateSource`, `http.localCertificate` with its validator, and the Kestrel listener; test a real HTTPS request and a certificate swap without a restart
- [x] 2.3 Add `marshal tls export` with tests, and expose port 8443 in the `Dockerfile`
- [x] 2.4 Write failing tests, then log and report the untrusted proxy address in every wrong setup
- [x] 2.5 Catch a failed service worker registration and test it; verify with Playwright on an untrusted certificate that setup, login and live updates work and no error page appears
- [x] 2.6 Correct `reverse-proxy.md` and `tls-and-domains.md` for Docker (English and German)

## 3. Models, health and startup

- [x] 3.1 Write failing tests with captured requests, then add `maxOutputTokens`, its Anthropic default, the "cut off" mark, and `num_ctx` for Ollama
- [x] 3.2 Write failing tests with fake servers, then add the model health warnings (unreachable, key refused, model missing, recovery, no completion calls)
- [x] 3.3 Write a failing test for `ha.url` without `tokenSecret` (one error line, no stack trace), then fix `ConfigurationStage`
- [x] 3.4 Write failing tests for a timeout in demo seeding and later seeding of memories, then fix both
- [x] 3.5 Log SQL only at `Debug`; comment out the example satellites, drop the unused example tasks and the fixed time zone; correct the docs that mention them and the retired model names
- [x] 3.6 Write failing tests, then implement `marshal check` with `IInstanceCheck` for models, embedding, Home Assistant, its MCP server and every service; document it in `reference/cli.md` (English and German)

## 4. Wizard

- [x] 4.1 Write failing tests for the step list: order, demo path, going back with `Esc` and `<`, answers kept, warning choices, review and changing one line, plain mode without a terminal
- [x] 4.2 Implement `ISetupStep` and move the existing questions into steps; extend `ISetupPrompter`, `ConsolePrompter`, `AnswersPrompter` and the fakes
- [x] 4.3 Write failing tests with fake servers for each `ISetupProbe` (Home Assistant: unreachable, bad token, no admin, no MCP integration, self-signed certificate; models: key, model list; not testable), for the `localhost` change and for `.local` names; then implement them
- [x] 4.4 Write failing tests, then implement the three ways to reach Marshal: config, `compose.yaml`, Caddyfile, pinned network, trusted address per proxy location, public URL, ports
- [x] 4.5 Write failing tests, then implement the model step: found models as choices, embedding server question and key, GPU block, warnings about speed and disk, `vision` and `price` for known Claude models
- [x] 4.6 Write failing tests, then implement the config editor choice (group, modes, mount); keep group and mode in the editor's file store and in `migrate-config`; verify in a container that both the web UI and the host user can save
- [x] 4.7 Write failing tests, then implement `ISetupService` with 3D printers, SearXNG, FreshRSS and single sign-on (next to the local login, redirect address, issuer check)
- [x] 4.8 Add CalDAV, notes, Seerr, Sonarr, Radarr, Jellyfin, GitHub and Proxmox the same way, the links for services that come later, and the test that compares the list with the config schema
- [x] 4.9 Write failing tests, then implement the custom MCP server and the plugin quickstart (template embedded in the image); verify that the copied plugin can be approved and used
- [x] 4.10 Write failing tests, then implement `SetupStateReader` and the change-settings mode: defaults, only changed keys, secrets kept, backup, edited `compose.yaml`

## 5. `install.sh`

- [x] 5.1 Detect LAN address (Linux, macOS, fallback), host name, time zone, GPU, disk, memory, ports and networks, and pass them on; test the functions with fake commands; add `--secrets`
- [x] 5.2 Implement the start: images, Ollama first, model downloads, start, health wait with logs on failure, link test, `marshal check`, exit codes; share the health wait with `update.sh` through a checked copy
- [x] 5.3 Implement the one ending: links, certificate note, setup code, Home Assistant token and steps, open problems, backups, update command; `--from-installer` for the wizard
- [x] 5.4 Add log rotation to the generated and the example `compose.yaml`

## 6. Existing installs

- [x] 6.1 Write failing tests for `marshal init --upgrade` from real 0.2.0 files: LAN, domain with proxies, edited `compose.yaml`, second run changes nothing
- [x] 6.2 Implement it, call it from `update.sh`, run `marshal check` after the update, and print the new link
- [x] 6.3 Update a real 0.2.0 install in all four cases of the migration plan, including a forced rollback, and record the results here
  Results (real 0.2.0 installs from the 0.2.0 image, updated by their own 0.2.0 `update.sh`, which started the 0.3.0 script served from a local `file://` release; image built with `--build-arg VERSION=0.3.0`; an admin account and a token made on 0.2.0 each time; the 0.2.0 models point at an unreachable address, so `marshal check` always shows 3 model warnings):
  - LAN, unedited: pass. HTTPS answers on the printed link (`https://10.0.0.35:8443/`), login with the old admin works there (204) and not over plain HTTP (400), the old token is the same identity over HTTP, `setup-code` says the account exists. compose.yaml changed only in header, image, 8443 port, logging and the read-only comment; config got `http.localCertificate` and `notifications.publicUrl`. A second `./update.sh` says "nothing to do"; a second `init --upgrade` says "Nothing to upgrade"; every file unchanged.
  - Domain with trusted proxies (`172.16.0.0/12`): pass. `config/` byte-identical, no 8443, compose.yaml only header, image, logging and comment; login through a real Caddy 204 before and after, direct HTTP login 400, token unchanged.
  - Edited compose.yaml: pass. Only the image line changed, `compose.yaml.new` has the new layout, config untouched, 8443 not published, the message names both files and the two config keys, update exit 0 with the open problem; following the message gives HTTPS and a normal re-run then says "Nothing changed".
  - Forced failure after the upgrade step: pass, twice. (a) `docker compose up` fails: complete rollback, 0.2.0 healthy, content, mode and owner of every file identical, the own `caddy/Caddyfile`, `notes.txt` and an older `compose.yaml.new` of the user kept. (b) 0.3.0 starts but never answers /health: same result, plus the database warning with the restore command (shown only because 0.3.0 ran).
  - Extra: 8443 taken by another container: update goes on, layout upgraded without HTTPS, config unchanged, message and the `install.sh` fix, exit 0, token unchanged.
  - Not covered: real Home Assistant, Ollama/GPU, bundled-Caddy domain install, rw config folder, a TTY with colours, macOS/busybox.

## 7. Verification and docs

- [x] 7.1 Install from a locally built image on a clean Debian machine or container for each way to reach Marshal, once with Ollama and a small model and once with a fake cloud server; create the admin account in a browser and get a chat reply
  Results so far (installs through `install.sh` from an image built with `--build-arg VERSION=0.3.0`; real Chromium for setup code, account, login, chat, System page; fake OpenAI-compatible server for chat and embeddings; throwaway data):
  - LAN with a cloud-style provider: pass (setup, logout/login, chat reply, token chat over plain HTTP 8080, honest health: the models warn when the server is stopped while `/health` stays 200).
  - Domain with the bundled Caddy: pass, with Caddy's internal CA (`tls internal`) and a hosts entry in the browser; this proves the Caddyfile route, the pinned proxy address, login behind HTTPS and no HTTP login; it does not prove ACME or a public name.
  - Existing proxy on the host (Caddy in host network, gateway trusted), in another container's network (subnet trusted): pass. On another machine: the wizard answer and the config are right, but a container cannot play another machine (its traffic reaches Marshal from the bridge gateway); the log named the real address, trusting it made login work.
  - Clean machine (fresh Debian container, Docker CLI and curl, host socket) and busybox `sh` for `install.sh` and `update.sh` (backup, config, rollback): pass. Without `ip`, `ss`, `timedatectl` nothing broke; the host address and the used ports are then unknown.
  - Real Home Assistant 2026.12 (demo lights and locks, MCP Server integration, long-lived token): pass, see the report; chat turn over HTTP with the printed token pass.
  - Re-run (change a setting, add a printer, editor off then on, save in the web UI, host user edits afterwards): pass.
  - Bundled Ollama with tiny models (`smollm2:135m`, `all-minilm`): pass in the installs of group 5 (real `ollama/ollama` container, models downloaded by `install.sh`, chat models and embedding answered in `marshal check`). Not repeated on the final code (the image needs about 9 GB on disk), and no chat reply through the browser with it.
- [x] 7.2 Look at the interactive wizard in a real terminal: every step, going back, warnings, review, 80 columns, `NO_COLOR`
  Results (tmux session at 80x24 and 120x30, colour and `NO_COLOR`; captures under the scratchpad `g7/tui/`): walked the LAN path with Ollama defaults, going back with Esc and "Go back" from both warnings, the multi-select, a failing service probe with Try again/Continue, the review and changing a line from it, writing the files; Ctrl+C at a question (exit 130, "nothing was written") and during an image download (exit 130, "nothing was started"). Found and fixed: text wrapped mid-word without the gutter and left the old question on screen after the redraw; a long answer broke mid-word; `NO_COLOR` did not reach the wizard container; Ctrl+C at a prompt continued on the prompt's row; the "later" services were one unreadable paragraph. Not walked in the terminal: the domain and proxy questions, German, the Home Assistant questions with a live probe (the answers are covered by tests and by 7.1).
- [x] 7.3 Rewrite the quick start, installation, Docker Compose, models, Home Assistant connection and upgrading pages, and add a page about the installer's questions (English and German)
- [x] 7.4 Update CLAUDE.md's repository map and the changelog (security, breaking setup code, new port), and run the full test suites and `openspec validate --strict`
