---
icon: fa-solid fa-terminal
description: "Jeder Befehl und jedes Flag des Programms marshal."
---

# Kommandozeile

Jeder Befehl und jedes Flag des Programms `marshal`. Der Container liefert `/app/marshal` mit und verlinkt es als `marshal` im `PATH`, du kannst es also im laufenden Container ausführen.

```sh
docker compose exec marshal marshal tokens list
```

Ohne Argumente startet das Programm den Webserver. Das erste Argument wählt einen Modus.

| Aufruf | Modus |
|---|---|
| `marshal` | Startet den Webserver. |
| `marshal init` | Richtet einen Installationsordner mit einem Assistenten ein. |
| `marshal backup` | Schreibt jetzt ein Backup neben den nächtlichen. |
| `marshal check` | Ruft jeden eingerichteten Dienst einmal auf und meldet, was nicht funktioniert. |
| `marshal migrate-config` | Wendet die Konfigurationsänderungen an, die ein Release braucht. |
| `marshal tokens <command>` | Verwaltet API-Tokens ohne Web-Anmeldung. |
| `marshal tls export` | Gibt das Root-Zertifikat von Marshals eigenem HTTPS-Zertifikat aus. |
| `marshal setup-code` | Erzeugt den einmaligen Code, der das Admin-Konto übernimmt. |
| `marshal demo <command>` | Entfernt die Demo-Daten oder legt sie an. |
| `marshal plugins validate <dir>` | Prüft einen Plugin-Ordner. |
| `marshal --export-openapi <file>` | Schreibt das OpenAPI-Dokument und beendet sich. |
| `marshal --export-openapi-dir <dir>` | Schreibt das OpenAPI-Dokument jeder unterstützten API-Version und beendet sich. |
| `marshal --print-api-version` | Gibt die neueste API-Version aus und beendet sich. |

Alle anderen Argumente gehen als Konfigurationsargumente an den ASP.NET-Core-Host. Marshal definiert keine weiteren Flags.

## `marshal init`

```sh
marshal init [--out <dir>] [--force] [--host-uid <uid>] [--host-gid <gid>] [--from-installer] [--result <file>]
marshal init --upgrade [--out <dir>] [--host-uid <uid>] [--host-gid <gid>] [--result <file>]
marshal init --non-interactive [--out <dir>] [--answers <file.yaml>] [--<answer> <value>]... [--secret <name>=@<file>|-]...
```

Richtet eine Installation ein: Der Befehl stellt ein paar Fragen und schreibt `compose.yaml`, `config/`, `secrets/` und `update.sh` nach `--out` (Standard: der aktuelle Ordner). Er braucht keine Konfiguration, keine Datenbank und kein Netzwerk und läuft in einem Einmal-Container, in den nur dieser Ordner eingehängt ist, nie in einer laufenden Instanz:

```sh
docker run --rm -it --user 0 -v "$PWD/marshal:/out" ghcr.io/lgruenzweilhtl/marshal:latest init --out /out --host-uid "$(id -u)"
```

Mit `--user 0` kann der Assistent die Secret-Dateien dem Benutzer geben, unter dem Marshal im Image läuft (siehe unten). Ohne funktioniert der Assistent auch, aber die Secret-Dateien bleiben beim Aufrufer, und er gibt den `chown`-Befehl aus, den du ausführen musst.

### Fragen

Der Assistent fragt in dieser Reihenfolge, und jede Frage hat einen Vorschlag. Eine Antwort wird beim Eingeben geprüft, und bei einer ungültigen fragt der Assistent erneut. Der Name in der ersten Spalte ist der Schlüssel der Antwortdatei und die Option für `--non-interactive`.

| Antwort | Gefragt | Vorschlag | Hinweise |
|---|---|---|---|
| `language` | immer | `en` | `en` oder `de`; die Sprache des Eigentümers. |
| `provider` | immer | `ollama` | `ollama`, `anthropic` oder `openai-compatible` (llama.cpp, vLLM, LM Studio). |
| `modelEndpoint` | nicht bei `anthropic` | `http://ollama:11434` bei Ollama | Die URL des Modellservers. Beim Ollama-Vorschlag startet die geschriebene `compose.yaml` auch einen Ollama-Container. Pflicht bei `openai-compatible`. |
| `fastModel`, `standardModel` | immer | `qwen3:8b`, `qwen3:30b` (Anthropic: `claude-haiku-5-5`, `claude-sonnet-5-5`) | Modellnamen für die schnelle und die Standard-Stufe. Modelle, die der Server auflistet, werden zur Auswahl angeboten; jeder andere Name bleibt möglich. Ohne GPU warnt der Assistent, dass lokale Modelle langsam sind, und zeigt die Downloadgröße; du kannst fortfahren oder zurückgehen. Bekannte Claude-Modelle bekommen `vision: true` und ihren Preis. |
| `embeddingSource` | nicht bei `ollama` | `same` (OpenAI-kompatibel), `bundled` (Anthropic) | Wo das Gedächtnismodell läuft: `same` (der Chat-Server), `bundled` (das Ollama dieser Installation) oder `other`. Anthropic hat keine Embeddings und bietet nur `bundled` und `other`. |
| `embeddingProvider`, `embeddingEndpoint` | `other` | `ollama`, keiner | Art und URL des anderen Embedding-Servers. Ein OpenAI-kompatibler kann einen eigenen Schlüssel haben (`embedding_key`). `--embedding-endpoint` allein bedeutet weiterhin `other`. |
| `embeddingModel` | immer | `bge-m3` | Ein mehrsprachiges Embedding-Modell. |
| `haUrl` | immer | keiner (übersprungen) | Die URL von Home Assistant. |
| `reach` | immer | `lan` | Wie du Marshal öffnest: `lan` (Marshal liefert HTTPS mit eigenem Zertifikat), `domain` (ergänzt Caddy mit öffentlichem Zertifikat) oder `proxy` (dein vorhandener Reverse-Proxy). Setzt immer `notifications.publicUrl`. |
| `hostAddress`, `httpsPort` | `lan` | erkannte Adresse, erster freier Port ab `8443` | Die Adresse im Zertifikat und der HTTPS-Port am Host. Port `8080` bleibt in jedem Fall veröffentlicht. |
| `httpPort` | Port `8080` ist am Host belegt | erster freier Port ab `8080` | Der Host-Port der HTTP-Adresse für Home Assistant und andere Clients mit Token. Der Port im Container bleibt `8080`. |
| `publicDomain` | `domain`, `proxy` | keiner | Die Domain (bei `proxy` auch eine vollständige `https://`-URL mit Pfad). Setzt bei einem echten Namen die Passkey-Domain der lokalen Anmeldung. |
| `proxyLocation` | `proxy` | `host` | Wo der Proxy läuft: `host`, `container` oder `machine`. Marshal vertraut nur der Adresse, die sich daraus ergibt. |
| `proxyNetwork`, `proxySubnet` | `container` | keiner | Das Docker-Netz des Proxys und, falls der Installer es nicht kennt, sein Subnetz. |
| `proxyAddress` | `machine` | keiner | Adressen oder CIDR-Netze des Proxys, durch Kommas getrennt. |
| `configEditor` | immer | `yes` | Ob Admins die Konfiguration in der Web-Oberfläche ändern dürfen. Ja hängt `./config` beschreibbar ein und gibt es deiner primären Gruppe (`--host-gid`) mit Gruppenschreibrecht und setgid und fügt diese Gruppe dem Marshal-Container hinzu; du bleibst Eigentümer. Nein hängt es schreibgeschützt ein. |
| `services` | immer | keiner | Eine Kommaliste der Dienste, die verbunden werden: `printers`, `searxng`, `freshrss`, `caldav`, `notes`, `seerr`, `sonarr`, `radarr`, `jellyfin`, `github`, `proxmox`, `sso`, `mcp` (ein weiterer MCP-Server) und `plugin` (das Beispiel-Plugin). `sso` braucht `reach` `domain` oder `proxy`. `sonarr`, `radarr` und `jellyfin` fügen `seerr` hinzu. Mail, Musik, Displays, Webhooks und der Coding-Executor richtest du nach dem Installer ein. |
| `printerName`, `printerUrl` | bei `printers` | keiner | Ein Drucker (interaktiv beliebig viele). |
| `searxngUrl` | bei `searxng` | keiner | Die URL deines SearXNG. |
| `freshrssUrl`, `freshrssUser` | bei `freshrss` | keiner | Die URL und der Benutzer von FreshRSS. |
| `caldavAccount`, `caldavUrl`, `caldavUser` | bei `caldav` | keiner | Ein CalDAV-Konto (interaktiv beliebig viele). |
| `notesRemote`, `notesBranch` | bei `notes` | Branch `main` | Das Git-Repository der Notizen. |
| `seerrUrl`, `sonarrUrl`, `radarrUrl`, `jellyfinUrl` | beim Dienst | keiner | Die Adressen der Medien-Dienste. |
| `githubRepo`, `githubId` | bei `github` | keiner | Ein Repository als `owner/name` und der Name, den das Modell dafür nutzt (interaktiv beliebig viele). |
| `proxmoxUrl`, `proxmoxTokenId`, `proxmoxFingerprint` | bei `proxmox` | keiner | Die https-Adresse, die Token-ID (`user@realm!name`) und für ein selbst signiertes Zertifikat dessen SHA-256-Fingerabdruck. |
| `mcpId`, `mcpUrl`, `mcpDescription` | bei `mcp` | keiner | Ein MCP-Server über HTTP (interaktiv beliebig viele). Die ID besteht aus Kleinbuchstaben und Ziffern, ist eindeutig und nicht `ha`. Der Server wird als `config/mcp/<id>.yaml` mit `untrusted: true` geschrieben. |
| `oidcAuthority`, `oidcClientId`, `oidcAdminGroup` | bei `sso` | Client-ID `marshal`, Gruppe `marshal-admins` | Die Aussteller-URL, die Client-ID und die Gruppe, deren Mitglieder Administratoren sind. Single Sign-on kommt neben die lokale Anmeldung. |
| `demo` | immer | `no` | Schaltet den [Demo-Modus](../guides/demo-mode.md) ein. Home Assistant und die Integrationen können leer bleiben. |

Secrets werden getrennt gefragt und verdeckt eingegeben: `anthropic_key` (Anthropic-API-Schlüssel, Pflicht bei `anthropic`), `openai_key` (optional bei `openai-compatible`), `embedding_key` (optional, für einen anderen OpenAI-kompatiblen Embedding-Server), `ha_token` (Pflicht, wenn `haUrl` gesetzt ist) und die Secrets der gewählten Dienste: `oidc_client`, `searxng_auth` (optional), `freshrss_api`, `moonraker_<drucker>` (optional), `caldav_<konto>`, `notes_token` (optional), `seerr_api_key`, `sonarr_api_key`, `radarr_api_key`, `github_pat` und `proxmox_token` und `mcp_<id>` (optional).

### Dateien

| Datei | Inhalt |
|---|---|
| `compose.yaml` | Marshal auf die Version des Images festgelegt, das den Assistenten ausgeführt hat, `./config` beschreibbar eingehängt (schreibgeschützt, wenn du den Konfigurationseditor ausschaltest), das Datenvolume und die Secrets als Docker-Secrets. Ein Ollama-Dienst, wenn die Endpunkte auf `ollama` zeigen. |
| `config/` | Die Beispielkonfiguration des Images mit deinen Antworten und ihren Kommentaren. Sie enthält nur Secret-Namen (zum Beispiel `tokenSecret: ha_token`), nie Werte. `config/mcp/ha.yaml` wird nur geschrieben, wenn Home Assistant gesetzt ist. |
| `secrets/<name>` | Eine Datei pro Secret, Modus `600`, im Besitz des Benutzers, unter dem Marshal im Image läuft. |
| `update.sh` | Das Update-Skript derselben Version, ausführbar. |

Dateien in deinem Besitz: `config/`, `compose.yaml` und `update.sh` bekommen die Benutzer-ID aus `--host-uid`, damit du sie bearbeiten kannst. `--host-gid` ist deine primäre Gruppe. Bei eingeschaltetem Konfigurationseditor gehört `config/` dieser Gruppe, und `compose.yaml` fügt sie dem Marshal-Container hinzu (`group_add`). Eine Datei, die Marshal speichert, gehört danach Marshals Benutzer, aber deiner Gruppe, sodass du sie weiter direkt bearbeiten kannst. Eine Installation als root hat keine eigene Gruppe und nutzt die Gruppe `1654`. Der Assistent überschreibt eine vorhandene `compose.yaml`, `update.sh`, `config/marshal.yaml` oder Secret-Datei nie, außer du bestätigst diese Datei (oder gibst `--force` an); andere vorhandene Beispieldateien bleiben erhalten und werden aufgelistet. Was er ersetzt, kopiert er vorher nach `backups/<Datum>-<Uhrzeit>/`; scheitert diese Kopie, schreibt er nichts.

Wenn die Dateien geschrieben sind, prüft der Assistent sie mit denselben Regeln, die Marshal beim Start anwendet. Ein Fehler erscheint mit dem Konfigurationsschlüssel, zum Beispiel `marshal.yaml: agent.maxSteps must be between 1 and 50.`, und der Befehl endet mit `1`.

### Erneut ausführen

In einem Ordner mit einer Installation (ein `compose.yaml` von Marshal und `config/marshal.yaml`) ändert der Assistent Einstellungen. Er liest die Installation, sodass jede Frage mit dem aktuellen Wert beginnt; ein Secret bleibt erhalten, ohne angezeigt zu werden, und ein neu eingegebenes ersetzt es. Die Ports der Installation selbst gelten nicht als „belegt“, und ihr festgelegtes Docker-Subnetz bleibt.

Installer und Installation müssen dieselbe Version haben. Weichen sie ab, ändert der Assistent nichts und beendet sich mit `1`: Nach einer neueren Version zuerst `./update.sh` ausführen; bei einem Installer, der älter ist als die Installation, den Installer der passenden Version verwenden.

Bevor er etwas schreibt, kopiert er `compose.yaml`, die Caddyfile und `config/` nach `backups/<Datum>-<Uhrzeit>/`, im selben Aufbau wie `update.sh`. Danach ändert er in `config/marshal.yaml` nur die Schlüssel, deren Wert abweicht; deine Kommentare und Änderungen bleiben. Auch in einer MCP-Server-Datei ändert sich ein Schlüssel nur, wenn sich deine Antwort dazu geändert hat: Ein selbst gewählter Token-Name bleibt.

`compose.yaml` wird nur ersetzt, wenn es noch dem entspricht, was Marshal für die alten Antworten geschrieben hat. Hast du die Datei bearbeitet, bleibt sie unverändert, die neue Fassung liegt in `compose.yaml.new`, und der Assistent gibt die abweichenden Zeilen aus (`-` alt, `+` neu), damit du sie übernehmen kannst. Eine Änderung, die `compose.yaml` nicht betrifft, lässt eine bearbeitete Datei in Ruhe und schreibt keine `compose.yaml.new`.

Ändert sich nichts, sagt der Assistent „Nothing changed“ und schreibt weder Datei noch Sicherung. Er meldet nicht, dass die Einstellungen geändert sind, wenn er eine Antwort nicht umsetzen konnte (eine bearbeitete `compose.yaml`, ein Dienst, den er nicht entfernen kann): Er listet sie als „Not applied“ auf und beendet sich mit `3`. Exit-Codes: `0` fertig, `1` fehlgeschlagen, `2` Aufruffehler, `3` geändert, aber ein Teil der Antworten wurde nicht umgesetzt.

### Nicht interaktiver Modus

`--non-interactive` fragt nichts. Die Antworten kommen aus den Optionen und aus einer Antwortdatei (eine YAML-Zuordnung von Antwort zu Wert; Optionen gewinnen). Fehlende Antworten nehmen den Vorschlag. Antworten ohne Vorschlag (ein Anthropic-Schlüssel, der Endpunkt eines OpenAI-kompatiblen Servers) werden aufgelistet, und der Befehl endet mit `1`, ohne etwas zu schreiben.

```sh
marshal init --non-interactive --out /out --provider anthropic --ha-url http://homeassistant.local:8123 \
  --secret anthropic_key=@/run/keys/anthropic --secret ha_token=-  < ha-token.txt
```

Ältere Skripte laufen weiter: `--public-domain` ohne `--reach` bedeutet `--reach domain`, und mit `--trusted-proxies` einen Proxy auf einem anderen Rechner unter diesen Adressen. Das Installationsskript übergibt außerdem Fakten über den Host (`--host-address`, `--host-name`, `--host-timezone`, `--gpu`, `--free-disk`, `--memory`, `--used-ports`, `--networks`, `--network-subnet`); jede ist optional.

`--from-installer` sagt, dass `install.sh` den Assistenten gestartet hat und den Rest übernimmt (Start, Modelle, Prüfungen und den Abschluss): Der Assistent druckt dann keine nächsten Schritte. `--result <Datei>` schreibt nach jedem erfolgreichen Lauf (auch wenn ein erneuter Lauf nichts geändert hat), was das Skript braucht, als `key=value`-Zeilen und nie ein Secret: `changed` (`yes` oder `no`), `reach`, `http_port`, `https_port`, `public_url`, `token_url`, je eine `link`-Zeile pro Adresse zum Öffnen, je eine `ollama_model`-Zeile pro Modell, das das Ollama der Installation haben muss, und `todo`-Zeilen für Dienste, die später einen Schritt brauchen. Keine der beiden Optionen ändert die Dateien, die der Assistent schreibt.

Secret-Werte kommen nie aus Optionen oder der Antwortdatei: `--secret <name>=@<file>` liest eine Datei, `--secret <name>=-` liest die Standardeingabe (für ein Secret), und `--secret <name>=<value>` wird abgelehnt.

### Eine Installation hochziehen

`marshal init --upgrade` führt [`update.sh`](../installation/upgrading.md) in einem Einmal-Container des neuen Images aus, nachdem es die Image-Zeile geändert hat und bevor es Marshal neu startet. Der Befehl fragt nichts und nimmt keine Antworten. Er bringt `compose.yaml` (und die Einstellungen, die dazugehören) vom Layout eines älteren Releases auf das Layout dieses Releases und legt keine Sicherung an: `update.sh` hat `compose.yaml`, `config/` und die Proxy-Dateien vorher nach `backups/` kopiert.

- **Eine LAN-Installation von 0.2.0** bekommt Marshals eigenes HTTPS: Port `8443` wird veröffentlicht, `http.localCertificate` deckt die Adresse des Hosts, seinen Namen und `localhost` ab, und `notifications.publicUrl` wird `https://<Adresse>:8443/`. Port `8080` bleibt. Der Konfigurationsordner bleibt schreibgeschützt.
- **Eine Installation hinter einem Proxy** (eine öffentliche URL auf einer Domain oder vertrauenswürdige Proxys) behält `http.trustedProxies`, die öffentliche URL und den Passkey-Namen unverändert und bekommt keinen HTTPS-Port.
- **Ein bearbeitetes `compose.yaml`** wird nie überschrieben. Es behält seinen Inhalt (`update.sh` hat nur die Image-Zeile geändert), das neue Layout kommt mit den abweichenden Zeilen nach `compose.yaml.new`, und `config/marshal.yaml` bleibt unberührt, damit kein HTTPS-Link versprochen wird, der nicht veröffentlicht ist. Die Meldung nennt die zwei Schlüssel, die du nach dem Zusammenführen der Datei setzt.
- **Ein belegter Port 8443** stoppt das Update nicht: Das neue Layout wird ohne HTTPS geschrieben, und die Meldung sagt, wie du es fertigstellst (den Port freimachen und den Installer der neuen Version im Ordner ausführen, der auf Wunsch nach einem anderen Port fragt).
- **Ein zweiter Lauf** ändert nichts. Eine Installation mit dem aktuellen Layout, auch eine, die wegen eines belegten Ports ohne HTTPS blieb, bleibt, wie sie ist.

Der Kopf des neuen `compose.yaml` nennt das Release, das die Datei geschrieben hat; ein späteres `marshal init` liest das Layout deshalb richtig und nennt die Datei nicht bearbeitet. Exit-Codes: `0` hochgezogen oder nichts zu tun, `1` fehlgeschlagen (nichts wird geschrieben), `2` falsche Aufrufargumente, `3` hochgezogen, aber etwas fehlt (der Port ist belegt, `compose.yaml` wurde bearbeitet). `update.sh` macht bei `0` und `3` weiter. `--result <Datei>` ergänzt die oben beschriebenen Zeilen um `layout` (`upgraded`, `current` oder `edited`) und `https` (`on`, `port`, `edited` oder `no`); die Links nennen HTTPS nur, wenn es eingerichtet ist.

### Darstellung

In einem Terminal zeichnet der Assistent eine Leiste mit einer Markierung pro Frage, faltet beantwortete Fragen auf eine Zeile zusammen und lässt dich Auswahlen mit den Pfeiltasten treffen. Er nutzt 24-Bit-Farben, wenn `COLORTERM` `truecolor` oder `24bit` sagt, sonst 256 Farben. Mit gesetztem `NO_COLOR` oder ohne Terminal gibt er dieselben Zeilen als reinen Text mit nummerierten Auswahlen und ohne Escape-Codes aus.

### Exit-Codes

| Code | Bedeutung |
|---|---|
| `0` | Die Dateien sind geschrieben und gültig. |
| `1` | Antworten fehlen oder sind ungültig, oder das Ergebnis ist nicht gültig. |
| `2` | Die Argumente waren falsch. |
| `130` | Du hast den Assistenten abgebrochen; es wurde nichts geschrieben. |

## `marshal backup`

```sh
marshal backup [--label <Name>]
```

Schreibt jetzt das nächtliche Backup (die Aufgabe `system-backup`): eine Online-Kopie der Datenbank, die Data-Protection-Schlüssel, den Ordner des lokalen HTTPS-Zertifikats (falls vorhanden) und den Gedächtnis-Export jedes Eigentümers, nach `/data/backups/<yyyyMMdd-HHmmss>-<Name>`. Ohne `--label` heißt der Name `manual`. Der Befehl gibt den Ordner als letzte Zeile aus. Er funktioniert, während Marshal läuft, und migriert oder ändert die Datenbank nicht.

```sh
docker compose exec marshal marshal backup --label before-experiment
```

Der Ordnername passt nicht zum Datumsmuster der nächtlichen Backups, daher löscht die Rotation (`maintenance.backupCopies`) ihn nie; lösche ihn selbst, wenn du ihn nicht mehr brauchst. Ein Label besteht aus Buchstaben, Ziffern, `.`, `_` und `-` und beginnt mit einem Buchstaben oder einer Ziffer. [`update.sh`](../installation/upgrading.md) verwendet das Label `pre-<Version>`.

| Code | Bedeutung |
|---|---|
| `0` | Das Backup ist geschrieben; der Ordner steht auf der Standardausgabe. |
| `1` | Das Backup ist fehlgeschlagen (ungültiges Label, Ordner existiert schon, Pfad nicht beschreibbar). Der Grund steht auf der Standardfehlerausgabe. |
| `2` | Die Argumente waren falsch. |

## `marshal check`

```bash
marshal check
```

Ruft jeden eingerichteten Dienst einmal auf und gibt je Prüfung eine Zeile aus, bei einem Fehler mit der Abhilfe:

```text
[ok]   model:fast: qwen3:4b answered.
[FAIL] ha: Home Assistant refused the credentials (ha.unauthorized). Fix: Check the API key, token or password secret and that its value is still valid.
[skip] mcp:files: The server is started as a program on demand; the check does not start it.
```

Die Ausgabe ist immer englisch, damit sie sich in Berichte und Foren kopieren lässt.

Der Befehl baut Marshals Dienste im laufenden Container auf. Er startet den Webserver nicht, öffnet keinen Port und berührt die Datenbank nicht, deshalb ist er neben der laufenden Instanz sicher. Secrets werden wie beim Start aufgelöst; ein fehlendes Pflicht-Secret ist eine eigene fehlgeschlagene Prüfung. Eine Zeile enthält nie ein Secret oder Text des externen Servers, nur, was Marshal selbst weiß (eine Abhilfe, einen Fehlercode, den Typ einer Ausnahme).

Das wird geprüft:

- Jedes Modell: die Listenabfrage des Anbieters (erreichbar, Schlüssel akzeptiert, Modell vorhanden, wie bei den [`model.*`-Warnungen](health-endpoints.md)), dann eine kurze echte Antwort. Das Embedding-Modell bekommt ein Embedding.
- Wenn eingerichtet: Home Assistant, jeder MCP-Server mit HTTP-Adresse (die Werkzeuge werden gelistet; ein Server, den Marshal als Programm startet, wird übersprungen), jeder Drucker, SearXNG, FreshRSS, jedes CalDAV-Konto, Seerr, Sonarr und Radarr sowie GitHub (ein Repository der Liste).
- Nicht geprüft, weil Marshal dafür keinen billigen lesenden Aufruf hat: Jellyfin (Marshal baut nur Links), Mail-Konten (pro Benutzer in der Web-Oberfläche eingerichtet), Proxmox (ein Plugin, das die API nur in seiner Sandbox erreicht) und das Notizen-Remote.

Eine Prüfung gibt nach zwei Minuten auf; ein Modell, das noch lädt, braucht vielleicht einen zweiten Lauf.

| Code | Bedeutung |
|---|---|
| `0` | Nichts ist fehlgeschlagen. |
| `2` | Mindestens eine Prüfung ist fehlgeschlagen. |

## `marshal migrate-config`

```sh
marshal migrate-config --from <Version> --dir <Config-Ordner> [--host-uid <uid>]
```

Wendet die Konfigurationsänderungen, die ein Release braucht, auf die Dateien einer Installation an: jede [Konfigurationsmigration](../development/config-migrations.md) zwischen `<Version>` (der Version, für die die Konfiguration geschrieben wurde) und der Version des laufenden Images. Der Befehl behält Kommentare und deine anderen Änderungen, listet jede Änderung auf und prüft das Ergebnis mit denselben Regeln wie der Start und [`marshal init`](#marshal-init). Er liest und schreibt nur Dateien: keine Datenbank, kein Netzwerk. Dateien, die er ändert, gehen an `--host-uid`.

`update.sh` startet ihn in einem Einmal-Container des neuen Images, als der Benutzer, dem die Dateien gehören:

```sh
docker run --rm --user 0 -v "$PWD:/out" ghcr.io/lgruenzweilhtl/marshal:<neue Version> migrate-config --from <alte Version> --dir /out/config --host-uid "$(id -u)"
```

Der Ordner `secrets/` neben `--dir` wird nur für Secret-Namen gelesen. Wäre eine migrierte Datei ungültig, gibt der Befehl jeden Schlüssel aus und schreibt nichts. Ein zweiter Lauf ändert nichts.

| Code | Bedeutung |
|---|---|
| `0` | Fertig, oder es war keine Änderung nötig. |
| `1` | Die Migration oder die Prüfung ist fehlgeschlagen; es wurde nichts geschrieben. |
| `2` | Die Argumente waren falsch. |

## `marshal tls export`

```sh
marshal tls export > marshal-root.pem
```

Gibt das Root-Zertifikat (PEM) aus, das das Zertifikat von [`http.localCertificate`](../configuration/marshal-yaml/http.md) signiert, nie einen privaten Schlüssel. Installiere es auf einem Gerät als vertrauenswürdiges Zertifikat, um Marshal dort ohne Warnung zu öffnen. Der Befehl liest die Datei im Datenordner und funktioniert, während Marshal läuft. Siehe [TLS und Domains](../installation/tls-and-domains.md#marshals-eigenes-zertifikat).

```sh
docker compose exec marshal marshal tls export > marshal-root.pem
```

| Code | Bedeutung |
|---|---|
| `0` | Das Zertifikat steht auf der Standardausgabe. |
| `1` | Es gibt noch kein Zertifikat (die Funktion ist aus oder Marshal lief nie damit) oder die Datei ist nicht lesbar. |
| `2` | Die Argumente waren falsch. |

## `marshal setup-code`

```sh
marshal setup-code
```

Erzeugt den einmaligen Einrichtungscode, der das Admin-Konto (den Eigentümer der Instanz) mit lokalen Zugangsdaten übernimmt, und gibt ihn einmal aus. Der Code hat 10 Zeichen aus einem Alphabet ohne verwechselbare Zeichen. Die Einrichtungsseite nimmt ihn in jeder Schreibweise an; Leerzeichen und Bindestriche werden ignoriert. Ein neuer Aufruf ersetzt den alten Code. Marshal speichert nur einen Hash und schreibt den Code nie ins Log; das Startlog nennt diesen Befehl, solange das Admin-Konto nicht existiert.

```text
Setup code for the admin account (it works once; a new call replaces it):
K7M2P9XQ4T
Open /setup in the browser and enter it there.
```

Existiert das Admin-Konto, gibt der Befehl `The admin account already exists, so no setup code is needed.` aus und keinen Code. Beide Fälle enden mit `0`; Argumente geben die Verwendung aus und enden mit `1`. Der [Installer](../installation/index.md) gibt außerdem einen Link aus, der den Code im URL-Fragment trägt (`/setup#code=...`); Browser senden das nie an einen Server. Siehe [lokale Konten](../guides/authentication/local-accounts.md).

## `marshal tokens`

Verwaltet API-Tokens für Maschinen-Clients. Die Befehle lesen `/config/marshal.yaml` und die Umgebung wie der Server, öffnen die Datenbank in `/data` und legen das Datenbankschema an, falls es noch nicht existiert. Tokens gehören dem Eigentümer der Instanz. Jedes Erstellen und Widerrufen wird mit der Akteursart `system` und dem Akteur `cli` ins Audit-Log geschrieben.

> [!NOTE]
> Führe diese Befehle gegen dasselbe `/config` und `/data` aus wie den Server. Im Container tun sie das standardmäßig.

### `marshal tokens create`

Erstellt ein Token und gibt seinen Klartext einmal aus.

```sh
marshal tokens create --name <name> --scope <scope|group|preset> [--scope ...] [--expires-in-days <days>]
```

| Flag | Pflicht | Beschreibung |
|---|---|---|
| `--name <name>` | ja | Eine Bezeichnung für das Token. |
| `--scope <name>` | ja, wiederholbar | Ein zu vergebender Scope, eine Scope-Gruppe oder eine Voreinstellung. Mindestens einer ist Pflicht. |
| `--expires-in-days <days>` | nein | Tage, bis das Token abläuft. Eine positive ganze Zahl. Ohne läuft das Token nicht ab. |

Bekannte Scopes:

| Scope | Erlaubt |
|---|---|
| `conversation:write` | Anfragen an die Unterhaltung schicken (die Home-Assistant-Komponente). |
| `tasks:read` | Aufgaben lesen. |
| `tasks:write` | Aufgaben anlegen und ändern. |
| `stats:cost` | Den Abschnitt `cost` von `GET /api/v1/stats` lesen. |
| `stats:attention` | Den Abschnitt `attention` von `GET /api/v1/stats` lesen. |
| `stats:tasks` | Den Abschnitt `tasks` von `GET /api/v1/stats` und das Live-Thema `health` lesen. |
| `stats:schedule` | `GET /api/v1/stats/schedule` lesen. |
| `admin` | Administrative Endpunkte. |
| `hooks:uptime-kuma` | Webhooks von Uptime Kuma posten. |
| `hooks:proxmox` | Webhooks von Proxmox VE posten. |
| `hooks:seerr` | Webhooks von Seerr posten. |

Gruppen und Voreinstellungen werden vor dem Anlegen des Tokens in einzelne Scopes aufgelöst:

| Name | Art | Scopes |
|---|---|---|
| `stats` | Gruppe | `stats:cost`, `stats:attention`, `stats:tasks`, `stats:schedule` |
| `tasks` | Gruppe | `tasks:read`, `tasks:write` |
| `mcp` | Gruppe | `mcp:read`, `mcp:write` |
| `hooks` | Gruppe | `hooks:uptime-kuma`, `hooks:proxmox`, `hooks:seerr` |
| `home-assistant` | Voreinstellung | `conversation:write`, `aitasks:write` und die Gruppe `stats` |

Das Token speichert und gibt die einzelnen Scopes aus. Keine Gruppe und keine Voreinstellung enthält `admin`. Ein unbekannter Scope scheitert mit `token.invalid_scope` und der Liste der bekannten Scopes.

Ausgabe bei Erfolg:

```text
Created token '<name>' (<token-id>) with scopes: <scopes>
<plaintext token>
Store it now; it is not shown again.
```

Marshal speichert nur einen Hash des Tokens. Nutze den Klartext in einem Header `Authorization: Bearer <token>`. Siehe [API-Authentifizierung](../api/authentication.md).

### `marshal tokens list`

```sh
marshal tokens list
```

Gibt eine Zeile pro Token aus: ID, Name, Scopes, Erstellungszeit und einen Zustand, der `active`, `expires <time>` oder `revoked` ist.

### `marshal tokens revoke`

```sh
marshal tokens revoke <token-id>
```

Widerruft ein Token über seine ID (aus `marshal tokens list`). Gibt `Revoked token <token-id>.` aus.

### Exit-Codes

| Code | Bedeutung |
|---|---|
| `0` | Erfolg. |
| `1` | Die Operation ist gescheitert. Die Fehlermeldung geht auf die Standardfehlerausgabe. |
| `2` | Die Argumente waren falsch. Der Hilfetext geht auf die Standardfehlerausgabe. |

## `marshal demo`

Entfernt die Beispieldaten des [Demo-Modus](../guides/demo-mode.md) für den Eigentümer der Instanz oder legt sie an. Die Befehle lesen `/config` und die Umgebung wie der Server, bauen die Dienste des Servers, ohne ihn zu starten, und migrieren die Datenbank, falls nötig. Jeder Befehl wird mit der Akteursart `system` und dem Akteur `demo` ins Audit-Log geschrieben.

### `marshal demo reset`

```sh
marshal demo reset
```

Löscht genau die Zeilen, die der Seeder aufgezeichnet hat, mit ihren Schritten und Gedächtniskanten. Zeilen, die du oder der Agent während der Demo angelegt haben, bleiben. Eine angelegte Unterhaltung, die du fortgesetzt hast, bleibt ebenfalls, weil deine Turns auf sie verweisen. Funktioniert mit ein- oder ausgeschaltetem Demo-Modus. Gibt `Removed <count> seeded demo rows.` aus.

Ein Neustart legt nach einem Reset nicht erneut an. Nutze dafür `marshal demo seed`.

### `marshal demo seed`

```sh
marshal demo seed
```

Legt die Beispieldaten erneut an, mit Zeiten relativ zu jetzt. Braucht `demo.enabled: true` und keine angelegten Daten (führe zuerst `marshal demo reset` aus). Das Anlegen des Gedächtnisses braucht das Embedding-Modell; ist es nicht erreichbar, wird das Gedächtnis übersprungen und der Rest angelegt. Gibt `Seeded <count> demo rows.` aus.

Die Exit-Codes sind dieselben wie bei `marshal tokens`.

## `marshal plugins validate`

```sh
marshal plugins validate <dir>
```

Prüft einen [Plugin](../configuration/plugins-format.md)-Ordner genauso, wie Marshal es beim Laden tut. Der Befehl braucht weder Konfiguration noch Datenbank oder Netzwerk und führt den Code des Plugins nicht aus. Der Ordnername muss der `id` des Plugins entsprechen.

Ein gültiges Plugin gibt aus, was es darf:

```text
sunshade 1.0.0 is valid.

Tools:
  sunshade.status  safe, trusted output, GET
  sunshade.set     confirm, untrusted output, GET POST, persists
Connections:
  api  URL set by the user, header Authorization
Settings:
  maxWind  default 40
```

Ein ungültiges Plugin gibt jeden Fehler als `file:line:column: message` auf der Standardfehlerausgabe aus und endet mit `1`. Falsche Argumente enden mit `2`.

## `marshal --export-openapi`

```sh
marshal --export-openapi <file>
```

Schreibt das OpenAPI-Dokument v1 nach `<file>`, ohne den Server zu starten, und legt fehlende Elternverzeichnisse an. Die Liste `servers` fehlt, weil die Weboberfläche die API auf ihrem eigenen Ursprung aufruft. Der Web-Build nutzt das, um seine API-Typen zu erzeugen (`npm run gen:api`). Ohne Dateiargument gibt es eine Hilfezeile aus und endet mit `2`. Siehe [OpenAPI](../api/openapi.md).

## `marshal --export-openapi-dir`

```sh
marshal --export-openapi-dir <dir>
```

Schreibt pro unterstützter API-Version eine Datei `v<major>.json` (zum Beispiel `v1.json`) nach `<dir>` und legt das Verzeichnis bei Bedarf an. Jede Datei hat denselben Inhalt wie die Ausgabe von `marshal --export-openapi`. Die Release-Prüfungen vergleichen damit jede veröffentlichte Version mit dem letzten Release. Ohne Verzeichnisargument gibt es eine Hilfezeile aus und endet mit `2`.

## `marshal --print-api-version`

```sh
marshal --print-api-version
```

Gibt die neueste unterstützte API-Version als `major.minor` aus (zum Beispiel `1.0`) und endet mit `0`. Es startet nichts und liest keine Konfiguration. Die Release-Prüfungen vergleichen sie mit der Docs-Version in `clay.yaml`.

## Umgebung

Die CLI beachtet dieselben Umgebungsvariablen wie der Server, zum Beispiel `MARSHAL__Paths__Config`, `MARSHAL__Paths__Data` und `MARSHAL__Paths__Secrets`. Siehe [Umgebungsvariablen](../configuration/environment-variables.md).

## Verwandte Seiten

::: cards
- [Machine-Tokens](../guides/authentication/machine-tokens.md)
- [Demo-Modus](../guides/demo-mode.md)
- [API-Authentifizierung](../api/authentication.md)
- [Datenverzeichnis](data-directory.md)
:::
