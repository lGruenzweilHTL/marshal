---
icon: fa-brands fa-docker
order: 10
description: "Baue das Marshal-Image und betreibe es mit Docker Compose."
---

# Mit Docker Compose installieren

Betreibe das veröffentlichte Marshal-Image mit Docker Compose. Du brauchst keinen Klon des Repositorys: Die Compose-Datei ist ein Download, und das Image enthält die Beispielkonfiguration.

## Installationsskript

Am schnellsten geht es mit `install.sh`. Die [Fragen des Installers](installer-questions.md) erklären, was es fragt. Das Skript prüft Docker und das Compose-Plugin, startet den Einrichtungsassistenten des Marshal-Images in einem Einmal-Container (derselbe wie [`marshal init`](../reference/cli.md#marshal-init)) und fragt, ob es Marshal starten soll. Danach lädt es die Images und die Ollama-Modelle, startet alles, wartet, bis Marshal gesund ist, öffnet jede Adresse, die es ausgibt, führt [`marshal check`](../reference/cli.md#marshal-check) aus und endet mit einer Zusammenfassung: die Links mit echten Adressen, der einmalige Einrichtungscode, ein Token für Home Assistant und alles, was noch nicht funktioniert, mit der Lösung. Jeden Docker-Befehl zeigt es an, bevor es ihn ausführt, und es sagt „läuft“ erst, wenn Marshal gesund ist.

```sh
curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/latest/download/install.sh | sh
```

Die Fragen liest es vom Terminal, daher funktioniert die Pipe. Starte es als dein eigener Benutzer (in der Gruppe `docker`), nicht als root.

| Option | Wirkung |
|---|---|
| `--dir <Ordner>` | Der Installationsordner. Ohne die Option fragt das Skript und schlägt `./marshal` vor. |
| `--version <x.y.z>` | Die zu installierende Image-Version. Das Skript eines Releases installiert dieses Release; eine Kopie aus dem Repository installiert ohne die Option `latest`. |
| `--allow-root` | Als root ausführen. Standardmäßig abgelehnt, weil die installierten Dateien sonst root gehören. |
| `--yes` | Nicht nach dem Ordner fragen (`./marshal` verwenden). |
| `--start`, `--no-start` | Marshal am Ende ohne Nachfrage starten oder nie. Ohne Terminal gibt es niemanden zum Fragen, und das Skript startet es, außer du gibst `--no-start` an. |
| `--secrets <Ordner>` | Für `-- --non-interactive`: ein Ordner mit einer Datei pro Secret (benannt wie `ha_token`). Er wird schreibgeschützt in den Assistenten eingehängt und nie verändert; auf der Kommandozeile stehen nur die Dateipfade. |
| `-- <Optionen>` | Alles nach `--` geht an `marshal init`, zum Beispiel `-- --non-interactive --answers answers.yaml`. |

Exit-Code des Skripts: `0`, wenn alles funktioniert, `2`, wenn Marshal mit offenen Problemen läuft (am Ende aufgelistet), `1`, wenn die Einrichtung scheiterte oder Marshal nicht läuft, `130` bei Abbruch. Starte es im Ordner einer Installation erneut, um [Einstellungen zu ändern](installer-questions.md#erneut-starten-um-einstellungen-zu-ändern) oder Offenes zu beenden, etwa einen Modell-Download: Es lädt nur, was fehlt.

Ohne Docker bricht das Skript mit einem Link zu den [Voraussetzungen](../getting-started/requirements.md) ab und schreibt nichts. Der Ordner, den es anlegt, enthält `compose.yaml`, `config/`, `secrets/` und [`update.sh`](upgrading.md). Die folgenden Schritte machen dasselbe von Hand.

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

   Die Compose-Datei nutzt `ghcr.io/lgruenzweilhtl/marshal:latest`. Sobald du Marshal ernsthaft betreibst, pinne eine Version (zum Beispiel `:<x.y.z>`), damit ein Update deine Entscheidung ist; siehe [Aktualisieren](upgrading.md).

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
   | `marshal` | `ghcr.io/lgruenzweilhtl/marshal:latest` | Port 8080 (HTTP) und, sobald du ihn einkommentierst, 8443 (HTTPS), `./config` schreibgeschützt unter `/config` eingehängt, benanntes Volume `marshal-data` unter `/data` |
   | `ollama` | `ollama/ollama:latest` | Modelle im Volume `ollama-models`, mit einer NVIDIA-GPU-Reservierung |

   Entferne den `deploy`-Block von `ollama`, wenn der Host keine NVIDIA-GPU hat, oder entferne den Dienst, wenn du andere Modellserver nutzt.

4. **Lade die Modelle**

   Nur mit Ollama. `install.sh` erledigt das für dich; von Hand:

   ```sh
   docker compose exec ollama ollama pull <model>
   ```

5. **Stell HTTPS davor**

   Browser-Sitzungen brauchen HTTPS. Lass entweder Marshal es in deinem Netzwerk selbst anbieten ([eigenes Zertifikat](tls-and-domains.md#marshals-eigenes-zertifikat), Port 8443 veröffentlichen) oder nutze einen [Reverse Proxy](reverse-proxy.md).

6. **Erstelle das Admin-Konto**

   Erstelle den einmaligen Setup-Code und öffne dann die HTTPS-Adresse mit `/setup`:

   ```sh
   docker compose exec marshal marshal setup-code
   ```

   Siehe [lokale Konten](../guides/authentication/local-accounts.md).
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
| Ports | 8080 (HTTP), 8443 (HTTPS mit Marshals eigenem Zertifikat, standardmäßig aus) |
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
