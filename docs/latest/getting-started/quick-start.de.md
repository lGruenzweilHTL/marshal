---
icon: fa-solid fa-play
order: 30
description: "Richte Marshal mit einem Befehl ein, starte es mit Ollama und HTTPS und melde dich an."
---

# Schnellstart

Richte Marshal mit einem Befehl ein, starte es mit Ollama und HTTPS und melde dich an. Am Ende hast du eine funktionierende Weboberfläche.

## Bevor du anfängst

- Docker mit dem Compose-Plugin und die [Voraussetzungen](requirements.md). Du brauchst weder git noch den Quellcode.
- Ein Hostname für Marshal, unten `<host>` genannt (zum Beispiel `marshal.lan`), den dein Browser auflösen kann.

## Schritte

::: steps
1. **Starte das Installationsskript**

   ```sh
   curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/latest/download/install.sh | sh
   cd marshal
   ```

   Das Skript prüft, ob Docker und Compose vorhanden sind, fragt nach dem Installationsordner (nimm `./marshal`), startet den Einrichtungsassistenten des Marshal-Images (den Befehl zeigt es vorher an) und fragt, ob Marshal starten soll. Antworte mit Nein: Die nächsten Schritte richten zuerst HTTPS ein. Starte es als dein eigener Benutzer, nicht als root. Siehe [`install.sh`](../installation/docker-compose.md#installationsskript).

   Willst du nur den Assistenten ohne das Skript starten:

   ```sh
   docker run --rm -it --user 0 -v "$PWD/marshal:/out" ghcr.io/lgruenzweilhtl/marshal:latest init --out /out --host-uid "$(id -u)"
   cd marshal
   ```

   Der Assistent fragt nach Sprache, Modellanbieter, Home Assistant, Domain, Anmeldung und Demo-Modus und bietet für jede Frage einen Vorschlag an. Nimm für den ersten Versuch die Vorschläge, antworte mit `<host>` als öffentlicher Domain und mit `172.16.0.0/12` als vertrauenswürdigem Proxy (die Docker-Netze, in denen Caddy läuft) und nimm `qwen3:8b` für beide Modellfragen, damit der Download kurz bleibt. Er schreibt `compose.yaml`, `config/`, `secrets/` und `update.sh` in den Ordner und prüft das Ergebnis mit den Regeln, die Marshal beim Start anwendet. Siehe [`marshal init`](../reference/cli.md#marshal-init).

2. **Prüfe `config/marshal.yaml`**

   Der Assistent behält die Kommentare der Beispielkonfiguration. Setz deine Zeitzone und deinen Namen:

   ```yaml
   instance:
     timeZone: Europe/Vienna
   owner:
     displayName: "Dein Name"
   ```

   Marshal startet nicht, wenn eine Datei in `/config` ein Secret im Klartext enthält. Der Assistent legt Secrets in `secrets/` ab, je eine Datei.

3. **Füge HTTPS hinzu**

   Leg `Caddyfile` im Ordner an:

   ```text
   <host> {
   	tls internal
   	reverse_proxy marshal:8080 {
   		flush_interval -1
   	}
   }
   ```

   Leg daneben `compose.caddy.yml` an:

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

   `tls internal` nutzt Caddys eigene Zertifizierungsstelle. Dein Browser warnt davor, bis du dieser Wurzel vertraust oder auf ein echtes Zertifikat wechselst ([TLS und Domains](../installation/tls-and-domains.md)).

4. **Starten**

   ```sh
   docker compose -f compose.yaml -f compose.caddy.yml up -d
   ```

5. **Lade die Modelle**

   Der Assistent hat diese Befehle ausgegeben; führ sie im Ordner aus:

   ```sh
   docker compose exec ollama ollama pull qwen3:8b
   docker compose exec ollama ollama pull bge-m3
   ```

6. **Leg das erste Konto an**

   Erzeuge den einmaligen Einrichtungscode mit `docker compose exec marshal marshal setup-code`. Öffne `https://<host>/setup`. Gib den Code, einen Anzeigenamen, einen Benutzernamen und ein Passwort mit mindestens 12 Zeichen ein. Dieses Konto wird Admin und übernimmt den Eigentümer der Instanz. Die Einrichtungsseite ist nicht mehr erreichbar, sobald der Eigentümer übernommen ist.
:::

## Prüfen, ob es funktioniert

```sh
docker compose logs marshal
curl -k https://<host>/health
```

`/health` liefert `{"status":"healthy"}` oder `{"status":"degraded"}` (beide mit HTTP 200). Öffne die Ansicht **Chat** in der Weboberfläche und schick eine Nachricht.

## Fehlerbehebung

- Der Container beendet sich: `docker compose logs marshal` listet jedes Konfigurationsproblem mit Datei und Schlüssel. Siehe [Fehlerbehebung](../guides/troubleshooting.md).
- Der Assistent meldet `Could not set the owner of secrets/...`: Er lief ohne `--user 0` und konnte die Secret-Dateien deshalb nicht dem Benutzer geben, unter dem Marshal läuft. Führ den ausgegebenen `sudo chown`-Befehl aus oder starte den Assistenten erneut mit `--user 0`.
- Die Einrichtung meldet, dass Marshal über HTTPS geöffnet werden muss: Du hast `http://...:8080` geöffnet. Nimm die HTTPS-Adresse.

## Verwandte Seiten

::: cards
- [Home Assistant verbinden](connect-home-assistant.md)
- [Installation mit Docker Compose](../installation/docker-compose.md)
:::
