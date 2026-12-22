---
icon: fa-solid fa-play
order: 30
description: "Set Marshal up with one command, start it with Ollama and HTTPS, and sign in."
---

# Quick start

Set Marshal up with one command, start it with Ollama and HTTPS, and sign in. You end with a working web interface.

## Before you start

- Docker with the Compose plugin and the [requirements](requirements.md). You do not need git or the source code.
- A hostname for Marshal, called `<host>` below (for example `marshal.lan`), resolvable from your browser.

## Steps

::: steps
1. **Run the installer**

   ```sh
   curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/latest/download/install.sh | sh
   cd marshal
   ```

   The script checks that Docker and Compose are there, asks for the install folder (accept `./marshal`), prints and runs the setup wizard of the Marshal image, and asks whether to start Marshal. Answer no: the next steps add HTTPS first. Run as your own user, not as root. See [`install.sh`](../installation/docker-compose.md#install-script).

   To run only the wizard, without the script:

   ```sh
   docker run --rm -it --user 0 -v "$PWD/marshal:/out" ghcr.io/lgruenzweilhtl/marshal:latest init --out /out --host-uid "$(id -u)"
   cd marshal
   ```

   The wizard asks for the language, the model provider, Home Assistant, the domain, the login and demo mode, and offers a default for every question. For a first try, accept the defaults, answer `<host>` as the public domain and `172.16.0.0/12` as the trusted proxy (the Docker networks Caddy sits in), and use `qwen3:8b` for both model questions to keep the download short. It writes `compose.yaml`, `config/`, `secrets/` and `update.sh` into the folder and checks the result with the rules Marshal applies at startup. See [`marshal init`](../reference/cli.md#marshal-init).

2. **Check `config/marshal.yaml`**

   The wizard keeps the comments of the example configuration. Set your time zone and name:

   ```yaml
   instance:
     timeZone: Europe/Vienna
   owner:
     displayName: "Your name"
   ```

   Marshal refuses to start when a file in `/config` contains a literal secret. The wizard keeps secrets in `secrets/`, one file each.

3. **Add HTTPS**

   Create `Caddyfile` in the folder:

   ```text
   <host> {
   	tls internal
   	reverse_proxy marshal:8080 {
   		flush_interval -1
   	}
   }
   ```

   Create `compose.caddy.yml` next to it:

   ```yaml [compose.caddy.yml]
   services:
     caddy:
       image: caddy:2
       restart: unless-stopped
       ports:
         - "443:443"
       volumes:
         - ./Caddyfile:/etc/caddy/Caddyfile:ro
         - caddy-data:/data
       depends_on:
         - marshal
   volumes:
     caddy-data:
   ```

   `tls internal` uses Caddy's own certificate authority. Your browser warns about it until you trust that root, or you move to a real certificate ([TLS and domains](../installation/tls-and-domains.md)).

4. **Start**

   ```sh
   docker compose -f compose.yaml -f compose.caddy.yml up -d
   ```

5. **Pull the models**

   The wizard printed these commands; run them in the folder:

   ```sh
   docker compose exec ollama ollama pull qwen3:8b
   docker compose exec ollama ollama pull bge-m3
   ```

6. **Create the first account**

   Create the one-time setup code with `docker compose exec marshal marshal setup-code`. Open `https://<host>/setup`. Enter the code, a display name, user name and a password of at least 12 characters. This account becomes the admin and claims the instance owner. The setup page is unavailable once the owner is claimed.
:::

## Check that it works

```sh
docker compose logs marshal
curl -k https://<host>/health
```

`/health` returns `{"status":"healthy"}` or `{"status":"degraded"}` (both HTTP 200). Open the **Chat** view in the web interface and send a message.

## Troubleshooting

- The container exits: `docker compose logs marshal` lists every configuration problem with file and key. See [troubleshooting](../guides/troubleshooting.md).
- The wizard prints `Could not set the owner of secrets/...`: it ran without `--user 0`, so it could not give the secret files to the user Marshal runs as. Run the `sudo chown` command it prints, or run the wizard again with `--user 0`.
- Setup shows that Marshal must be opened over HTTPS: you opened `http://...:8080`. Use the HTTPS address.

## Related

::: cards
- [Connect Home Assistant](connect-home-assistant.md)
- [Docker Compose installation](../installation/docker-compose.md)
:::
