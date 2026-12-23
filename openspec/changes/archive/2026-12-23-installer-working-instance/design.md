# Design

## Context

See the proposal for the audit's findings. Facts that shape the design:

- The browser session needs HTTPS (`Secure` cookies, `Request.IsHttps`), also on `localhost`. Clients with a bearer token work over HTTP.
- `marshal-ha` uses Home Assistant's shared HTTP session and cannot accept a private certificate.
- The wizard runs in a one-shot container: it cannot see the host's addresses, GPU, ports or time zone, but it can reach LAN servers the way the later container does.
- 0.2.0's `update.sh` downloads and runs the target release's `update.sh`, so 0.3.0 can migrate `compose.yaml`.
- `config/` belongs to the host user; Marshal runs as uid and gid 1654.

## Decisions

### D1. One question decides how Marshal is reached

`reach` has three answers. All keep port 8080 published for clients with a token (another host port when 8080 is taken).

| Answer | Written |
|---|---|
| `lan` (default) | `http.localCertificate` with the names, port `8443:8443` |
| `domain` | a `caddy` service, `caddy/Caddyfile`, ports 80 and 443, a pinned network, `http.trustedProxies` = Caddy's fixed address |
| `proxy` | the domain or URL, and `http.trustedProxies` from a second question |

The second question for `proxy` is where the proxy runs:
- **On this host:** the gateway address of the pinned network.
- **In a container:** the wizard adds the proxy's network to `compose.yaml` as an external network and trusts its subnet. `install.sh` reads name and subnet with `docker network inspect`.
- **On another machine:** the IP address the user enters.

`install.sh` picks the pinned subnet from a fixed list of `/24` networks and takes the first one no Docker network or host route uses. A re-run keeps the subnet.

`notifications.publicUrl` is always set: the domain URL, or `https://<LAN IP>:8443/`.

*Alternative:* Caddy for everyone. Rejected by the user; its LAN certificates last hours, and clients need the name in advance.

### D2. Marshal makes its own LAN certificate

New interface `ILocalCertificateSource` (`Current` certificate, `RootPem`), v1 `LocalCertificateStore`. Options: `http.localCertificate: { enabled, names, port }`, off by default.

- At startup it creates a root (10 years) and a server certificate (397 days) for the configured names and addresses in `/data/tls` with mode 600. The root carries name constraints for exactly these names, so a stolen key is of little use elsewhere.
- Kestrel gets the certificate through `ServerCertificateSelector`. A daily check renews it 30 days before it ends and swaps it without a restart. Changed names create a new server certificate from the same root; if the root's constraints do not cover them, a new root, with a log line.
- `marshal tls export` prints the root certificate, for users who want to install it.

*Alternative:* the wizard writes a certificate next to the secrets. Rejected: nobody would renew it, and the private key would leave `/data`.

Passkeys cannot work on an IP address, so the web UI hides them there.

### D3. Setup code

- When the owner is unclaimed, `marshal setup-code` creates a code (10 characters from an alphabet without look-alikes, about 50 bits), stores its hash and prints the code once. A new call replaces the old code. The startup log names the command, never the code.
- `POST /api/v1/auth/local/setup` gets an optional `setupCode`. Missing or wrong answers `auth.setup_code_required` or `auth.setup_code_invalid`, counted by the login rate limit. The hash is deleted when the owner is claimed.
- The installer prints the code and a link with the code in the URL fragment (`/setup#code=...`), which browsers never send to a server. The setup page fills the field and removes the fragment.
- The first OIDC login still claims the owner without a code, because the identity provider has already checked the user and its group.
- `AntiforgeryValidationMiddleware` skips its checks for a bearer header only outside `/api/v1/auth/`.

*Alternative:* only allow the claim from a private address. Rejected: the LAN is exactly where the risk is.

### D4. Home Assistant tools fail closed

- The example config, the wizard and a config migration use `/api/mcp/assist`. The migration changes only a URL that ends in `/api/mcp`.
- Older Home Assistant versions answer 404 there. The Home Assistant integration then uses `/api/mcp` and raises a health warning. New interface `IMcpEndpointResolver`, v1 `HaMcpEndpointResolver`.
- `HaTargetResolver` returns "unresolved", and therefore `confirm`, for arguments that address something in a form it does not know (`entity_id`, `device_id`, `area_id`, `floor_id`, `label_id`, `target`, `service`, `action`).
- When the server is reached through `/api/mcp`, a call without any target is unresolved too, unless the tool is on a short list of read-only Assist tools (for example `GetLiveContext`). Through `/api/mcp/assist` such calls keep today's tier, so exposed scripts still run without asking.

No new model-facing tools; tiers only become stricter. The exact tool names and arguments are checked first against a real Home Assistant in a container (task 1.1).

**Task 1.1 result.** Checked with Home Assistant 2026.12.3 (`stable`) and 2026.9.4 in throwaway containers (demo lights and locks, an exposed light and script, the lock not exposed, the MCP server integration, an administrator token). In 2026.12 the integration has no Assist choice any more: its entry is "All LLM APIs". `/api/mcp` then lists dozens of tools more than the Assist ones, among them `homeassistant__call_action` (`action`, `target` with `entity_id`/`device_id`/`area_id`/`floor_id`/`label_id`, `data`), `config__*` (update core config, remove entity, delete area, change devices), `automation__*`, `script__list_scripts`, `repairs__*` and `system_log__*`. `/api/mcp/assist` lists only the Assist tools for exposed entities (about 30, including `script__say_hello` without arguments and `homeassistant__GetLiveContext`); `call_action` is "not found" there and `intent__HassTurnOn` with the name of the hidden lock answers "No matching entities are exposed". A call of `homeassistant__call_action` with `lock.unlock` on the hidden lock through `/api/mcp` answered `success` and the lock was unlocked. **The risk is real in 0.2.0:** that tool has none of the arguments `HaTargetResolver` knows, so it resolved to the untargeted target, no rule with a `domain` matched, and the example `ha.*` rule gave `safe`; the same goes for every `config__*` tool. The new risk tests fail against the 0.2.0 resolver for exactly these calls. 2026.9.4 also answers on `/api/mcp/assist` (GET 405 like the main address, POST 200, the same tool list), and there `/api/mcp` serves only the Assist API that the entry was configured with, so the exposure depends on the Home Assistant version and the entry. No supported version therefore answers 404 on `/api/mcp/assist`: the fallback of this decision only protects versions older than 2026.9 and costs one request at connect. The design stays as written; the `/api/mcp` mode is the default for unknown targets. Review follow-up: the endpoint state belongs to the server with id `ha` only (other servers are never resolved, so a second Home Assistant or another product cannot make the main address look exposed-only); through the main address only `intent__*` tools get `name`/`area`/`floor`/`domain` resolved, every other tool with such arguments is unresolved; the 0.3.0 config migration touches only `id: ha` or servers with the origin of `ha.url`.

### D5. Wizard as a list of steps

`SetupWizard` becomes an ordered list of `ISetupStep` (`Id`, `AppliesTo(draft)`, `Run(draft, prompter)`), with one implementation per question group. The draft holds all answers, so going back shows the earlier answer as the default.

- `Esc` goes back one question; without arrow keys the input `<` does. `ISetupPrompter` returns "answered" or "back".
- Every warning offers "Continue", "Try again" and "Go back".
- The last step is a review of all answers. Choosing a line opens that question again.

Order: language; real or demo; Home Assistant; models; how Marshal is reached; config editor; more services; review. Demo skips Home Assistant and services, because it simulates only what is not configured, and mixing both confuses.

`install.sh` passes what only the host knows: `--host-address`, `--host-name`, `--host-timezone`, `--gpu`, `--free-disk`, `--memory`, `--used-ports`, `--networks`.

**LAN address:** `ip -4 route get 1.1.1.1` (`src`, sends nothing), on macOS the interface of the default route, else the first address of `hostname -I` outside Docker networks. It is shown as an editable default, because a VPN can win the route.

### D6. Testing answers

New interface `ISetupProbe` (`ProbeAsync(draft)` → ok, warning text, or not testable), one implementation per target: Home Assistant (reachable, token valid, administrator, MCP integration, time zone), Anthropic, Ollama, OpenAI-compatible, and each service. The clients of the integrations are reused.

- A name that only exists later (`ollama`) is "not testable" and says nothing.
- `localhost` and `127.0.0.1` are rewritten to `host.docker.internal`, with a note, and `compose.yaml` gets `host.docker.internal:host-gateway`.
- A failing `.local` name explains that containers cannot resolve it and asks for the IP address.
- One attempt per answer, no automatic retry, so Home Assistant does not ban the address.

### D7. Services

New interface `ISetupService` (`Id`, `Name`, `Questions`, `Operations(answers)`, `Probe`), so a service is one class. The step lists all of them for multiple choice.

- **Asked in the wizard:** 3D printers, SearXNG, FreshRSS, CalDAV, notes, Seerr, Sonarr, Radarr, Jellyfin, GitHub, Proxmox, single sign-on, custom MCP server, plugin quickstart.
- **Listed with a link, because they need a login or devices that exist only later:** mail accounts, music, displays, webhooks (Uptime Kuma, Proxmox), coding executor.

A test compares the list with the integrations in the config schema, so a new integration cannot be forgotten.

- **Single sign-on** is added next to the local login. The wizard shows the redirect address and checks the issuer. It is offered only with a domain or proxy.
- **Custom MCP server:** id, HTTP URL and optional token; written to `config/mcp/<id>.yaml` with `untrusted: true`. Local commands (`stdio`) stay in the docs, because they must exist in the image.
- **Plugin quickstart:** copies `templates/plugins/example` (embedded in the image) and `marshal.d.ts` to `config/plugins/`. The plugin stays inactive until an admin approves it, as today. The ending links to the page that explains the next step.

### D8. Models

- With a detected NVIDIA runtime the GPU block is written. Without one the wizard keeps the default models, warns that replies will be slow, shows download size and free disk, and offers to go back and choose another provider or model (the user's decision).
- Models found on a reachable server are offered as choices. For an OpenAI-compatible server the wizard asks where embeddings come from: the same server, another one, or a bundled Ollama.
- `embedding.apiKeySecret` is set when both use the same server. `vision: true` and `price` are set for known Claude models.
- `install.sh` starts Ollama first, pulls each distinct model with `ollama pull` (progress visible), then starts Marshal. Demo data can therefore be embedded.
- **In Marshal:** new option `models.<name>.maxOutputTokens` (default 16,000 for Anthropic, unset for others); `contextLength` is sent to Ollama as `num_ctx`.

### D9. `marshal check`

New CLI command. It asks every `IInstanceCheck` (`Id`, `RunAsync` → ok, failed or skipped, with a message and a fix) and prints one line each. v1 implementations: each model tier (one short reply), embedding, Home Assistant connection, Home Assistant MCP, and each configured service. Exit code 0 when everything passed, 2 when something failed. `update.sh` runs it after an update as information only.

`/system/health` gets a cheap version for models: a listing request to each provider, at most every 5 minutes. It costs nothing at cloud providers.

### D10. Start and ending in `install.sh`

1. Check Docker, ports, disk and an existing install before the wizard.
2. After writing: pull images, start Ollama, pull models, start the rest.
3. Wait for `/health` with the function from `update.sh`. A restarting container stops the wait; status, the last log lines and the next step are shown.
4. Request `/api/v1/auth/antiforgery` through each final link. 200 proves HTTPS and proxy trust.
5. Run `marshal check`.
6. Create the token `home-assistant` with the `home-assistant` preset unless one exists, and print it once with the URL `http://<LAN IP>:8080` and the component's steps.
7. One ending: links, a note about the certificate warning, the setup code, open problems with their fix, where backups are, and the update command.

Exit code: 0 when all passed, 2 when Marshal runs with open problems, 1 when it does not run. `marshal init` no longer prints next steps when `install.sh` started it (`--from-installer`).

### D11. Config editor

One question, default "Yes". "Yes" mounts `./config:/config:rw`, gives `config/` recursively to the host user and their primary group (`--host-gid`) with group write and setgid, and adds that group to the Marshal container (`group_add` in `compose.yaml`). A file saved in the web UI belongs to Marshal's user but to the host user's group, so both can edit it in place. An install as root uses group 1654 instead. The writer, the editor's atomic replace and `migrate-config` keep group and mode. "No" keeps `:ro`. `compose.yaml`, `secrets/` and `update.sh` are never mounted.

### D12. Running the installer again

- `SetupStateReader` turns `config/`, `compose.yaml` and the names in `secrets/` into a draft. Secrets are shown as "keep the current value".
- `config/` is patched with only the operations whose value changed, so comments and other edits stay.
- `compose.yaml` is generated. The wizard renders the file for the *old* answers with the template of the version that wrote it. If it equals the file on disk (ignoring the image tag), it is replaced. If not, the user edited it: the wizard shows the difference, writes `compose.yaml.new` and says what to do.
- `compose.yaml` and `config/` are copied to `backups/<stamp>/` first, like `update.sh` does. When the copy fails, nothing is changed.
- What the operator removes is removed: keys, list entries and the files of MCP servers. Only the plugin quickstart stays, because it may be edited; the setup says so.
- Turning the config editor on gives the whole `config/` tree to the shared group, not only the files that change.
- The installer changes only an install of its own version. Otherwise it changes nothing and points to `update.sh` or the matching installer.

### D13. Existing installs

`update.sh` of 0.3.0 runs `marshal init --upgrade` in the target image after `migrate-config`. It uses D12 with the 0.2.0 template and no questions:
- `notifications.publicUrl` with a domain → `proxy`, nothing changes in the trust settings.
- Otherwise → `lan` with the detected address, so 8443 is added.
- The config folder stays read-only; the installer can change that later.

If `compose.yaml` was edited, it keeps its content except the image line, `compose.yaml.new` holds the new layout, and `config/marshal.yaml` is left alone, so `http.localCertificate` and the public URL never promise an HTTPS port that is not published; the ending names the keys to set after merging. If port 8443 is taken, the new layout is written without HTTPS (not the old layout: the header must name the new version, or the file would be read as 0.2.0 again and the installer could not add HTTPS later), and the ending says how to finish. Neither stops the update; `init --upgrade` exits with `3` and `update.sh` goes on.

Call order in `update.sh`: backup, `migrate-config`, image line, `init --upgrade` (so the install already names the version that runs it; `--upgrade` also accepts an older image line), restart, health, then links, `marshal check` and the setup code, which are warnings only. `init --upgrade` makes no backup (`update.sh --rollback` takes the newest folder of `backups/`). Rollback restores `compose.yaml`, `config/` and the proxy files (`compose.yaml.new`, `caddy/`) from the backup, removes only the files the update made, and never touches other files. A second run changes nothing, and an install that went without HTTPS because of a taken port is not asked again.

### D14. Smaller fixes

- The time zone is always written: Home Assistant's, else the host's.
- Example satellites and tasks are commented out or left out.
- Compose sets log rotation (10 MB, 3 files); EF Core logs SQL only at `Debug`.
- `ConfigurationStage` reports option errors before it reads the secret catalog.
- `DemoSeedService` ignores cancellation only when the host is stopping.
- `reverse-proxy.md` gets the correct trusted addresses for Docker.
- `install.sh --secrets <dir>` mounts a folder read-only for non-interactive installs.

## Risks / Trade-offs

- [A browser warning on every new device in LAN mode] → The ending explains it and how to install the root certificate.
- [The LAN address changes] → The certificate also covers the host name; running the installer again updates the address. The docs recommend a fixed address.
- [Tokens travel unencrypted over HTTP 8080 on the LAN] → Same as today; needed for Home Assistant. Documented, and the port can be bound to one address.
- [Trusting the gateway address: some Docker setups (Docker Desktop, rootless) show LAN clients as the gateway, so they could forge forwarded headers] → Only in the "proxy on this host" case. The wizard says so and suggests the bundled Caddy; the setup code and login do not depend on the client address.
- [`/api/mcp/assist` or the tool arguments differ from the docs] → Task 1.1 checks them before D4 is built.
- [Stricter Home Assistant rules ask for confirmation more often on old Home Assistant versions] → Accepted; the health warning says why.
- [`num_ctx` raises memory use on Ollama] → The wizard's defaults follow the GPU memory; the option exists already and was ignored until now.
- [The change is large] → Task groups are independent and mergeable one by one; security comes first, and `release` is only updated at the end.

## Migration Plan

1. Merge the task groups to master in order. Nothing is published until the release PR.
2. Test an update of a real 0.2.0 install: unedited, edited `compose.yaml`, behind a proxy, and a forced rollback.
3. Release 0.3.0. The upgrade notes name the setup code, the new port and the stricter Home Assistant rules.

Rollback: `update.sh --rollback`; the database migration only adds a column, so 0.2.0 still starts.

## Open Questions

None that block the work. Task 1.1 settles the Home Assistant details.
