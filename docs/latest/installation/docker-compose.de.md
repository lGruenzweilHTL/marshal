---
icon: fa-brands fa-docker
order: 10
description: "Baue das Marshal-Image und betreibe es mit Docker Compose."
---

# Mit Docker Compose installieren

Betreibe das veröffentlichte Marshal-Image mit Docker Compose. Du brauchst keinen Klon des Repositorys: Die Compose-Datei ist ein Download, und das Image enthält die Beispielkonfiguration.

## Bevor du anfängst

- Die [Voraussetzungen](../getting-started/requirements.md).
- Docker mit Docker Compose. Einen Klon des Repositorys brauchst du nur, um [das Image selbst zu bauen](#aus-dem-quellcode-bauen).

## Schritte

::: steps
1. **Lade die Compose-Datei und die Beispielkonfiguration**

   ```sh
   mkdir marshal && cd marshal
   curl -fsSLO https://raw.githubusercontent.com/lGruenzweilHTL/marshal/master/deploy/docker-compose.yml
   mkdir config
   docker run --rm --user "$(id -u):$(id -g)" --entrypoint cp -v "$PWD/config:/out" \
     ghcr.io/lgruenzweilhtl/marshal:latest -r /app/config.example/. /out/
   ```

   Die Compose-Datei nutzt `ghcr.io/lgruenzweilhtl/marshal:latest`. Sobald du Marshal ernsthaft betreibst, pinne eine Version (zum Beispiel `:0.2.0`), damit ein Update deine Entscheidung ist; siehe [Aktualisieren](upgrading.md).

   Bearbeite `config/marshal.yaml`. Die [Konfigurationsreferenz](../configuration/index.md) listet jeden Schlüssel.

2. **Stell die Secrets bereit**

   `marshal.yaml` verweist auf ein Secret über seinen Namen (zum Beispiel `tokenSecret: ha_token`). Marshal liest den Wert in dieser Reihenfolge aus:

   1. der Umgebungsvariable `MARSHAL_SECRET_<NAME>` (Name in Großbuchstaben) oder der Datei `/run/secrets/<name>`;
   2. verschlüsselten Zeilen in der Datenbank, gesetzt in der Weboberfläche.

   Für Docker-Secrets kommentierst du die `secrets`-Einträge in der Compose-Datei ein:

   ```yaml
   services:
     marshal:
       secrets:
         - anthropic_key
   secrets:
     anthropic_key:
       file: ./secrets/anthropic_key
   ```

   Siehe [Secrets](../guides/secrets.md).

3. **Starten**

   ```sh
   docker compose up -d
   ```

   Die Beispieldatei startet zwei Dienste:

   | Dienst | Image | Zweck |
   |---|---|---|
   | `marshal` | `ghcr.io/lgruenzweilhtl/marshal:latest` | Port 8080, `./config` schreibgeschützt unter `/config` eingehängt, benanntes Volume `marshal-data` unter `/data` |
   | `ollama` | `ollama/ollama:latest` | Modelle im Volume `ollama-models`, mit einer NVIDIA-GPU-Reservierung |

   Entferne den `deploy`-Block von `ollama`, wenn der Host keine NVIDIA-GPU hat, oder entferne den Dienst, wenn du andere Modellserver nutzt.

4. **Lade die Modelle**

   ```sh
   docker compose exec ollama ollama pull <model>
   ```

5. **Stell HTTPS davor**

   Browser-Sitzungen brauchen HTTPS. Siehe [Reverse Proxy](reverse-proxy.md).
:::

## Aus dem Quellcode bauen

Für einen eigenen Build klonst du das Repository, kommentierst den `build`-Block in `deploy/docker-compose.yml` ein (und setzt `image: marshal:local`), kopierst `deploy/config.example` nach `deploy/config` und führst in `deploy/` `docker compose up -d --build` aus. Mit `--build-arg VERSION=<x.y.z>` zeigt die Systemansicht eine Version an.

## Prüfen, ob es funktioniert

```sh
docker compose logs marshal
```

Beim Start prüft Marshal die Konfiguration, öffnet und migriert dann die Datenbank, löst dann die Secrets auf und startet dann alles andere. Ein Fehler gibt eine Zeile pro Problem mit Datei und Schlüssel aus und beendet sich mit Code `1`:

```text
marshal: startup failed (2 errors)
  marshal.yaml  embedding.provider  must be ollama or openai-compatible.
  marshal.yaml  embedding.model  is required.
```

Setz `logging.logLevel.default: Debug`, um Stacktraces zu ergänzen. `GET /health` meldet Datenbank, Konfiguration, Secrets, MCP-Server, Gedächtnis und Home Assistant.

## Der Container

| Punkt | Wert |
|---|---|
| Basis | `mcr.microsoft.com/dotnet/aspnet:10.0` plus `git` und `openssh-client` (Notizen-Remotes) |
| Benutzer | `app` (nicht root) |
| Port | 8080 |
| Standardwerte | `MARSHAL__Paths__Config=/config`, `MARSHAL__Paths__Data=/data`, `MARSHAL__Paths__Secrets=/run/secrets` |
| CLI | `docker compose exec marshal marshal tokens ...` |

> [!WARNING]
> Marshal braucht nie einen Docker-Socket. Häng keinen ein.

Wenn du `/data` per Bind-Mount statt als benanntes Volume einhängst, mach es für den Container-Benutzer `app` beschreibbar.

## Verwandte Seiten

::: cards
- [Volumes und Aufbau](volumes-and-layout.md)
- [Umgebungsvariablen](../configuration/environment-variables.md)
- [Aktualisieren](upgrading.md)
:::
