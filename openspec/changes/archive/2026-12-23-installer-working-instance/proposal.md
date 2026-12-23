# Installer that ends with a working instance

## Why

The 0.2.0 installer stops after `docker compose up -d` and prints a link that cannot work: Marshal's login needs HTTPS, and the installer sets none up. An audit of the installer (five areas, with test installs of the published release) found more gaps of the same kind: no model is downloaded, Home Assistant cannot reach Marshal, wrong answers are only checked for their syntax, and a crash loop is reported as "Marshal is running". It also found two security problems: anyone who reaches the port can claim the admin account, and some Home Assistant actions can run without confirmation.

After the installer exits, Marshal should work completely. Only creating the admin account is left to the user.

## What Changes

**Reaching Marshal**
- The installer asks how browsers reach Marshal: LAN only, a domain without a proxy, or an existing reverse proxy.
- LAN only: Marshal serves HTTPS itself on port 8443 with a certificate it creates and renews. Domain: the installer adds Caddy. Existing proxy: the installer works out the trusted address.
- Plain HTTP on 8080 stays for Home Assistant and other clients with a token.
- The final links show real addresses (domain, LAN IP, `localhost`) and are tested before they are printed.

**A complete start**
- The installer detects a GPU, downloads the chosen Ollama models with progress, waits until Marshal is healthy and runs `marshal check` (a real model call, a real embedding, Home Assistant and every configured service).
- It creates the token for Home Assistant and prints the exact steps for the component.
- It ends with one summary that also names what does not work yet.

**Wizard**
- Answers are tested while they are given. A failed test warns and never blocks.
- The user can go back to any earlier question, also from a warning, and sees a review before anything is written.
- A "Connect more services?" step lists every service built into Marshal, custom MCP servers and a plugin quickstart.
- It asks whether the config editor in the web UI may save.
- Time zone, public URL, trusted proxies and the embedding key are set without a question.
- Running the installer again changes settings: current values are the defaults, only changes are written, and a backup is made first.

**Security**
- Claiming the instance owner needs a one-time setup code that the installer prints. A bearer header no longer skips the HTTPS and antiforgery checks of the login endpoints.
- Marshal uses Home Assistant's MCP address that offers only exposed entities, and asks for confirmation when it cannot tell what a Home Assistant call acts on.

**Bugs in Marshal found by the audit**
- Claude replies are cut off at 1,024 tokens; the context length never reaches Ollama; health shows no model problems; `ha.url` without a token secret crashes with a stack trace; a timeout while demo data is seeded stops the host; the service worker fails loudly with an untrusted certificate; every SQL statement is logged.

**Existing installs**
- This ships as release 0.3.0. `update.sh` moves a 0.2.0 install to the new layout as part of the normal update. A `compose.yaml` the user edited is not overwritten.

## Capabilities

### New Capabilities
- `local-https`: Marshal serves HTTPS with its own certificate for names and addresses on the LAN.
- `instance-check`: `marshal check` tests from the running container whether the configured models and services work.

### Modified Capabilities
- `instance-setup`: how Marshal is reached, tested answers, going back, services step, change-settings mode, complete start, ending.
- `instance-update`: moves an install to the layout of the target release.
- `human-auth`: setup code for claiming the owner; login endpoints always need HTTPS and an antiforgery token.
- `home-assistant`: exposed-only MCP address; calls with unknown targets are unresolved.
- `model-routing`: output limit; context length sent to the provider.
- `system-health`: model warnings; forwarded-header warning in every wrong setup.
- `demo-mode`: a failed seed never stops the host.

## Non-goals

- Creating the admin account in the installer.
- Installing or configuring the Home Assistant component from the installer, or changing `marshal-ha` (for example an option for private certificates).
- DNS challenges for certificates, or a public certificate for LAN-only installs.
- Pinning the certificate of a Home Assistant server with a self-signed certificate; the wizard asks for its HTTP address.
- AMD and Intel GPU setup for Ollama; the wizard only detects NVIDIA.
- Translating the wizard into German.
- Installing on Windows without WSL, and images other than amd64.
- Connecting mail accounts, push targets and other settings that belong to a user; the web UI does that.

## Impact

- **Code:** `src/Marshal.Api/Cli/Setup`, new `check`, `setup-code` and `tls` commands, `src/Marshal.Api/Auth`, `src/Marshal.Api/Hosting` (HTTPS listener), `src/Marshal.Integrations.HomeAssistant`, model provider factories, health providers, `web/src/auth` (setup code), service worker registration.
- **Scripts and image:** `install.sh`, `update.sh`, `scripts/style.sh`, `Dockerfile` (port 8443, plugin template), `deploy/docker-compose.yml`, `deploy/config.example`.
- **API:** `setupCode` is an optional field in the v1 setup request, so the contract check passes, but a request without it is refused. This is a deliberate behavior change for security.
- **Database:** one migration for the hash of the setup code.
- **Dependencies:** no new packages. Caddy is a new optional container.
- **Docs:** quick start, installation, TLS, reverse proxy, models, Home Assistant connection, CLI reference and upgrading (English and German).
