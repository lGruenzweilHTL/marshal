---
icon: fa-brands fa-docker
order: 10
description: "Build the Marshal image and run it with Docker Compose."
---

# Install with Docker Compose

Run the published Marshal image with Docker Compose. You need no clone of the repository: the compose file is one download, and the image carries the example configuration.

## Install script

The quickest way is `install.sh`. The [installer's questions](installer-questions.md) explain what it asks. It checks Docker and the Compose plugin, runs the setup wizard of the Marshal image in a one-shot container (the same as [`marshal init`](../reference/cli.md#marshal-init)), and asks whether to start Marshal. It then downloads the images and the Ollama models, starts everything, waits until Marshal is healthy, opens every address it will print, runs [`marshal check`](../reference/cli.md#marshal-check) and ends with one summary: the links with real addresses, the one-time setup code, a token for Home Assistant, and everything that does not work yet with its fix. It prints every Docker command before it runs it, and it says "running" only when Marshal is healthy.

```sh
curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/latest/download/install.sh | sh
```

The questions are read from the terminal, so the pipe works. Run it as your own user (in the `docker` group), not as root.

| Option | Effect |
|---|---|
| `--dir <folder>` | The install folder. Without it the script asks and suggests `./marshal`. |
| `--version <x.y.z>` | The image version to install. The script of a release installs that release; without it a copy from the repository installs `latest`. |
| `--allow-root` | Run as root. Refused by default, because the installed files would belong to root. |
| `--yes` | Do not ask for the folder (use `./marshal`). |
| `--start`, `--no-start` | Start Marshal at the end without asking, or never. Without a terminal there is nobody to ask and the script starts it, unless you pass `--no-start`. |
| `--secrets <folder>` | For `-- --non-interactive`: a folder with one file per secret (named like `ha_token`). It is mounted read-only into the wizard and never changed; only the file paths appear on the command line. |
| `-- <options>` | Everything after `--` goes to `marshal init`, for example `-- --non-interactive --answers answers.yaml`. |

Exit code of the script: `0` when everything works, `2` when Marshal runs with open problems (listed at the end), `1` when the setup failed or Marshal does not run, `130` when you cancel. Run it again in the folder of an install to [change settings](installer-questions.md#run-it-again-to-change-settings) or to finish what was left open, such as a model download: it downloads only what is missing.

Without Docker the script stops with a link to the [requirements](../getting-started/requirements.md) and writes nothing. The folder it creates holds `compose.yaml`, `config/`, `secrets/` and [`update.sh`](upgrading.md). The steps below do the same by hand.

## Before you start

- The [requirements](../getting-started/requirements.md).
- Docker with Docker Compose. A clone of the repository is only needed to [build the image yourself](#build-from-source).

## Steps

::: steps
1. **Download the compose file and the example configuration**

   ```sh
   mkdir marshal && cd marshal
   curl -fsSLO https://raw.githubusercontent.com/lGruenzweilHTL/marshal/master/deploy/docker-compose.yml
   mkdir config
   docker run --rm --user "$(id -u):$(id -g)" --entrypoint cp -v "$PWD/config:/out" \
     ghcr.io/lgruenzweilhtl/marshal:latest -r /app/config.example/. /out/
   ```

   The compose file uses `ghcr.io/lgruenzweilhtl/marshal:latest`. Once you run Marshal for real, pin a version (for example `:<x.y.z>`) so an update is your decision; see [upgrading](upgrading.md).

   Edit `config/marshal.yaml`. The [configuration reference](../configuration/index.md) lists every key.

2. **Provide secrets**

   A secret is referenced by name in `marshal.yaml` (for example `tokenSecret: ha_token`). Marshal reads the value from, in order:

   1. the environment variable `MARSHAL_SECRET_<NAME>` (name upper-cased), or the file `/run/secrets/<name>`;
   2. encrypted rows in the database, set in the web interface.

   For Docker secrets, uncomment the `secrets` entries in the compose file:

   ```yaml
   services:
     marshal:
       secrets:
         - anthropic_key
   secrets:
     anthropic_key:
       file: ./secrets/anthropic_key
   ```

   See [secrets](../guides/secrets.md).

3. **Start**

   ```sh
   docker compose up -d
   ```

   The example file starts two services:

   | Service | Image | Purpose |
   |---|---|---|
   | `marshal` | `ghcr.io/lgruenzweilhtl/marshal:latest` | Port 8080 (HTTP) and, once you uncomment it, 8443 (HTTPS), `./config` mounted read-only at `/config`, named volume `marshal-data` at `/data` |
   | `ollama` | `ollama/ollama:latest` | Models in the volume `ollama-models`, with an NVIDIA GPU reservation |

   Remove the `deploy` block of `ollama` if the host has no NVIDIA GPU, or remove the service if you use other model servers.

4. **Pull models**

   Only with Ollama. `install.sh` does this for you; by hand:

   ```sh
   docker compose exec ollama ollama pull <model>
   ```

5. **Put HTTPS in front**

   Browser sessions need HTTPS. Either let Marshal serve it on your network ([own certificate](tls-and-domains.md#marshals-own-certificate), publish port 8443) or use a [reverse proxy](reverse-proxy.md).

6. **Create the admin account**

   Create the one-time setup code, then open the HTTPS address and `/setup`:

   ```sh
   docker compose exec marshal marshal setup-code
   ```

   See [local accounts](../guides/authentication/local-accounts.md).
:::

## Build from source

To run your own build, clone the repository, uncomment the `build` block in `deploy/docker-compose.yml` (and set `image: marshal:local`), copy `deploy/config.example` to `deploy/config` and run `docker compose up -d --build` in `deploy/`. Pass `--build-arg VERSION=<x.y.z>` to show a version in the system view.

## Check that it works

```sh
docker compose logs marshal
```

At startup Marshal checks the configuration, then opens and migrates the database, then resolves secrets, then starts everything else. A failure prints one line per problem with file and key, and exits with code `1`:

```text
marshal: startup failed (2 errors)
  marshal.yaml  embedding.provider  must be ollama or openai-compatible.
  marshal.yaml  embedding.model  is required.
```

Set `logging.logLevel.default: Debug` to add stack traces. `GET /health` reports database, config, secrets, MCP servers, memory and Home Assistant.

## The container

| Item | Value |
|---|---|
| Base | `mcr.microsoft.com/dotnet/aspnet:10.0` plus `git` and `openssh-client` (notes remotes) |
| User | `app` (not root) |
| Ports | 8080 (HTTP), 8443 (HTTPS with Marshal's own certificate, off by default) |
| Defaults | `MARSHAL__Paths__Config=/config`, `MARSHAL__Paths__Data=/data`, `MARSHAL__Paths__Secrets=/run/secrets` |
| CLI | `docker compose exec marshal marshal tokens ...` |

> [!WARNING]
> Marshal never needs a Docker socket. Do not mount one.

If you bind-mount `/data` instead of using a named volume, make it writable by the container user `app`.

## Related

::: cards
- [Volumes and layout](volumes-and-layout.md)
- [Environment variables](../configuration/environment-variables.md)
- [Upgrading](upgrading.md)
:::
