---
icon: fa-solid fa-list-check
order: 15
description: "What the installer asks, why, the default and what to choose; how to run it again and how to run it without questions."
---

# The installer's questions

What `install.sh` asks, why it asks, what the default is and what to choose. The questions come from the setup wizard ([`marshal init`](../reference/cli.md#marshal-init)). Each question has a default, so you can press Enter all the way through.

## How the wizard works

- It runs in a one-shot container and writes nothing until you have seen the review at the end. Ctrl+C before that changes nothing.
- It tests your answers while you give them: Home Assistant, model servers and the services. A failed test shows the reason and offers **Continue**, **Try again** and **Go back**. A test never blocks you, and it tries once so that Home Assistant does not ban your address.
- You can go back to an earlier question: press `Esc`. Without arrow keys (no terminal, or `NO_COLOR` set) type `<`. The earlier answer is the default.
- The last screen lists all answers without secret values. Pick a line to change it, or confirm to write.
- The wizard speaks English. The language you choose is the language of your account in Marshal.
- Time zone, public URL, trusted proxies and the embedding key are set without a question.

When the wizard is done, `install.sh` pulls the images and models, starts Marshal, waits until it is healthy and tests every link before it prints one summary. See [install script](docker-compose.md#install-script).

## 1. Language

Asks for `en` or `de`. This is the language Marshal answers in. Default: `en`.

## 2. Demo mode

Asks whether to run a [demo instance](../guides/demo-mode.md): simulated devices, a printer, mail and sample history. Default: no. Choose yes to look around without connecting anything. A demo instance skips the Home Assistant and services questions, because demo mode only simulates what is not configured and mixing both is confusing. You still need a model.

## 3. Home Assistant

Asks for Home Assistant's address and a long-lived access token of an **administrator**. Press Enter on the address to skip. Marshal uses the token to read your home and to control it. Home Assistant's voice integration needs a different token, which the installer creates at the end ([connect Home Assistant](../getting-started/connect-home-assistant.md)).

The wizard tests the answer in this order: Home Assistant answers, the certificate is trusted, the token is valid, the token belongs to an administrator, and the MCP server integration answers at `/api/mcp/assist`. It reads the time zone from Home Assistant and uses it for Marshal.

| You see | What to do |
|---|---|
| The address points to `localhost` or `127.0.0.1` | The wizard changes it to `host.docker.internal`, which is the host as the Marshal container sees it, and says so. |
| A `.local` name does not resolve | Containers cannot resolve `.local` names. Enter the IP address. |
| The certificate is not trusted | Home Assistant uses a self-signed certificate that Marshal cannot check. Enter its `http://` address, for example `http://10.0.0.20:8123`. |
| The token is not an administrator's | Marshal needs an administrator to read which entities you exposed. Create the token with an administrator account. |
| No MCP server at `/api/mcp/assist` | In Home Assistant add the integration **Model Context Protocol** (older versions call it **Model Context Protocol Server**), or continue and add it later. |

## 4. Models

Marshal needs a chat model for two tiers (fast, standard) and an embedding model for memory. See [models setup](models-setup.md) for the tiers and keys.

**Provider.** `Ollama` (default), `Anthropic` or an OpenAI-compatible server (llama.cpp, vLLM, LM Studio).

| Choice | What happens |
|---|---|
| Ollama, default address `http://ollama:11434` | `compose.yaml` gets an Ollama container. The installer downloads the models after the wizard, with progress. |
| Ollama or another server you run | Enter its address. The wizard lists the models it finds so you can pick one. A model the server does not list gets a warning. |
| Anthropic | Asks for an API key (typed hidden). Defaults are `claude-haiku-5-5` and `claude-sonnet-5-5`. Anthropic has no embeddings, so the wizard asks where the memory model runs. |
| OpenAI-compatible | Asks for the address, an optional key and where embeddings come from: the same server, the bundled Ollama, or another server. A chat-only server cannot compute embeddings. |

Defaults for Ollama are `qwen3:8b` (fast), `qwen3:30b` (standard) and `bge-m3` (embeddings, multilingual). The installer shows the download size, about 26 GB for the three, and warns when less is free on the disk where Docker keeps its data.

**With an NVIDIA GPU.** The installer detects it when Docker has the `nvidia` runtime (the NVIDIA Container Toolkit). The Ollama container then uses the GPU. The standard model alone is a download of about 19 GB; with a small GPU choose a smaller model.

**Without an NVIDIA GPU.** The models run on the CPU. Replies are slow and voice answers can take a minute. The wizard only warns and keeps your choice. Choose **Continue** to keep the defaults, or **Go back** and pick a smaller model or a cloud provider such as Anthropic. AMD and Intel GPUs are not set up by the installer.

Known Claude models get `vision: true` and their price, so the cost view works.

## 5. How you open Marshal

Browsers need HTTPS to sign in. This question decides where the HTTPS comes from. Home Assistant and other clients with a token use plain HTTP on port 8080 in every case. If 8080 is taken on the host, the wizard asks for another host port.

| Choice | HTTPS comes from | Choose it when |
|---|---|---|
| **Only on my network** (default) | Marshal itself, on port 8443, with a certificate it creates and renews | Marshal is used at home, without a domain |
| **Through a domain** | The bundled Caddy container, with a public certificate | You own a domain, its DNS record points to this host, and ports 80 and 443 can be reached from the internet |
| **Through a domain behind my existing reverse proxy** | Your proxy | You already run Traefik, nginx, Caddy or similar |

What a browser shows:

- **Only on my network:** `https://<address>:8443/` shows a certificate warning once per device, because Marshal made the certificate itself. Accept it, or install Marshal's root certificate on the device to remove the warning. Passkeys do not work on an IP address; sign in with the password. The wizard asks for the address in the certificate (detected, change it if a VPN won) and the HTTPS port (first free port from 8443). A fixed address for the host avoids a new certificate when it changes. See [TLS and domains](tls-and-domains.md#marshals-own-certificate) and the [security notes](../concepts/security-model.md#the-installer-and-the-first-login).
- **Through a domain:** `https://<domain>/` shows a normal certificate once Caddy has got it, which takes a minute. The wizard stops with a warning when port 80 or 443 is in use on the host. Marshal trusts only Caddy's fixed address on a Docker network the installer pins.
- **Behind an existing proxy:** the browser shows whatever your proxy serves. The wizard asks for the domain (or a full `https://` URL with a path) and where the proxy runs, and sets the trusted address:

  | The proxy runs | Marshal trusts |
  |---|---|
  | On this host (outside Docker) | The gateway of Marshal's Docker network. With Docker Desktop or rootless Docker every client of port 8080 can look like the gateway; use the bundled Caddy there. |
  | In a Docker container on this host | The subnet of the proxy's network. Marshal joins that network. |
  | On another machine | The IP address you enter. |

  Your proxy forwards to `marshal:8080` (container) or the published port (host). See [reverse proxy](reverse-proxy.md) for the proxy's configuration.

The answer also sets `notifications.publicUrl`, the address in push links.

## 6. Config editor

Asks: "Let admins change the configuration in the web UI?" Default: yes.

- **Yes:** `./config` is mounted writable. The folder belongs to you and your primary group, with group write, and the Marshal container gets that group. A file saved in the web UI stays editable by you on the host. This is the way to set up most services that the installer does not ask about. See [config editor](../configuration/config-editor.md).
- **No:** `./config` is mounted read-only. Change files on the host and Marshal reloads or restarts.

Run as root (not recommended), the group is `1654`. `compose.yaml`, `secrets/` and `update.sh` are never mounted into Marshal.

## 7. More services

Optional. Pick any of these from a list; each pick asks for the address and, where needed, a secret:

| Service | Asks for |
|---|---|
| 3D printers (Moonraker) | Name and address, as many as you want |
| Web search (SearXNG) | Address. SearXNG must allow JSON results; the wizard says which setting to change |
| RSS (FreshRSS) | Address and user |
| Calendars (CalDAV) | Account name, address, user |
| Notes (git repository) | Remote and branch |
| Media requests (Seerr), Series (Sonarr), Movies (Radarr), Media links (Jellyfin) | Addresses; Sonarr, Radarr and Jellyfin add Seerr |
| GitHub repositories (read only) | `owner/name` and a name for the model |
| Proxmox VE (read only) | Address, token id, certificate fingerprint |
| Single sign-on (OpenID Connect) | Issuer, client id, administrator group. Only with a domain or proxy. Added next to the local login, which stays; the wizard shows the redirect address to register at your provider |
| Other MCP server (HTTP) | Id, address, optional token. Written to `config/mcp/<id>.yaml` as untrusted: what the server returns counts as third-party text. See [custom MCP servers](../guides/integrations/custom-mcp-servers.md). Programs started on demand (stdio) are set up by hand |
| Plugin quickstart | Nothing. Copies an example plugin and `marshal.d.ts` into `config/plugins/`. The plugin stays pending until an admin reads and approves it under System > Configuration. See [plugins](../guides/integrations/plugins.md) |

Secrets are typed hidden and stored in `secrets/`, one file each, never in `config/`.

These need a login in the browser or a device that exists later, so the wizard only lists them with a link: mail accounts, music, displays, webhooks (Uptime Kuma, Proxmox notifications, Seerr) and the coding executor. The ending repeats the list of what you picked that still needs a step.

## 8. Review

All answers on one screen, without secret values. Change a line or confirm. Then the files are written.

## Run it again to change settings

Run the installer in the folder of an install (`install.sh --dir <folder>`, or `marshal init` in a one-shot container). The wizard starts with the current values, shows a secret as kept, and changes only what you changed.

- It copies `compose.yaml`, the Caddyfile and `config/` to `backups/<date>-<time>/` first. If the copy fails, nothing is changed.
- It patches `config/marshal.yaml` key by key, so comments and your edits stay. Things you set in the web UI stay.
- If you edited `compose.yaml`, the file stays as it is. The new version is written to `compose.yaml.new` with the lines that differ; merge them and run `docker compose up -d`. The wizard then exits with `3` and lists what it did not apply.
- Unticking a service removes it. The plugin quickstart is the exception: the plugin may hold your edits, so it stays and the wizard says so.
- The installer and the install must have the same version. After a newer release run `./update.sh` first.
- It also finishes what an earlier run left open, such as a model download.

## Run it without questions

For scripts, pass everything after `--`:

```sh
sh install.sh --dir ./marshal --yes --secrets ./my-secrets -- --non-interactive --answers answers.yaml
```

`--secrets` is a folder with one file per secret (`anthropic_key`, `ha_token`, ...). It is mounted read-only and never changed. Answers come from `answers.yaml` or options; missing answers use the defaults, and missing answers without a default stop the run with `1` and a list. Every answer is listed in [`marshal init`](../reference/cli.md#questions).

| Exit code of `install.sh` | Meaning |
|---|---|
| `0` | Everything works |
| `2` | Marshal runs, with open problems (listed at the end, each with its fix) |
| `1` | The setup failed, or Marshal does not run |
| `130` | You cancelled |

## Check that it works

The last lines say "Marshal is running." and show links with a setup code. Open one, create the admin account and send a message in **Chat**.

## Related

::: cards
- [Quick start](../getting-started/quick-start.md)
- [Models setup](models-setup.md)
- [TLS and domains](tls-and-domains.md)
- [Upgrading](upgrading.md)
- [`marshal init`](../reference/cli.md#marshal-init)
:::
