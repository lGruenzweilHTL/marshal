---
icon: fa-solid fa-list-check
order: 15
description: "Was der Installer fragt, warum, was der Standard ist und was du wählst; wie du ihn erneut startest und ohne Fragen ausführst."
---

# Die Fragen des Installers

Was `install.sh` fragt, warum er fragt, was der Standard ist und was du wählen solltest. Die Fragen kommen vom Setup-Assistenten ([`marshal init`](../reference/cli.md#marshal-init)). Jede Frage hat einen Standard, du kannst also durchgehend Enter drücken.

## So arbeitet der Assistent

- Er läuft in einem Einmal-Container und schreibt nichts, bevor du die Übersicht am Ende gesehen hast. Strg+C davor ändert nichts.
- Er testet deine Antworten, während du sie gibst: Home Assistant, Modellserver und die Dienste. Ein fehlgeschlagener Test zeigt den Grund und bietet **Continue**, **Try again** und **Go back** an. Ein Test blockiert dich nie und versucht es nur einmal, damit Home Assistant deine Adresse nicht sperrt.
- Du kannst zu einer früheren Frage zurück: drücke `Esc`. Ohne Pfeiltasten (kein Terminal oder `NO_COLOR` gesetzt) tippe `<`. Die frühere Antwort ist der Standard.
- Der letzte Bildschirm listet alle Antworten ohne Secret-Werte. Wähle eine Zeile, um sie zu ändern, oder bestätige zum Schreiben.
- Der Assistent spricht Englisch. Die Sprache, die du wählst, ist die Sprache deines Kontos in Marshal.
- Zeitzone, öffentliche URL, vertrauenswürdige Proxys und der Embedding-Schlüssel werden ohne Frage gesetzt.

Ist der Assistent fertig, lädt `install.sh` Images und Modelle, startet Marshal, wartet bis es gesund ist und testet jeden Link, bevor es eine Zusammenfassung ausgibt. Siehe [Installationsskript](docker-compose.md#installationsskript).

## 1. Sprache

Fragt nach `en` oder `de`. Das ist die Sprache, in der Marshal antwortet. Standard: `en`.

## 2. Demo-Modus

Fragt, ob eine [Demo-Instanz](../guides/demo-mode.md) laufen soll: simulierte Geräte, ein Drucker, Mail und Beispielverlauf. Standard: nein. Wähle ja, um dich umzusehen, ohne etwas zu verbinden. Eine Demo-Instanz überspringt die Fragen zu Home Assistant und zu den Diensten, weil der Demo-Modus nur simuliert, was nicht konfiguriert ist, und beides zu mischen verwirrt. Ein Modell brauchst du trotzdem.

## 3. Home Assistant

Fragt nach der Adresse von Home Assistant und einem langlebigen Zugriffstoken eines **Administrators**. Drücke Enter bei der Adresse, um zu überspringen. Marshal nutzt das Token, um dein Zuhause zu lesen und zu steuern. Die Sprachintegration von Home Assistant braucht ein anderes Token, das der Installer am Ende erstellt ([Home Assistant verbinden](../getting-started/connect-home-assistant.md)).

Der Assistent testet die Antwort in dieser Reihenfolge: Home Assistant antwortet, das Zertifikat wird akzeptiert, das Token ist gültig, das Token gehört einem Administrator, und die MCP-Server-Integration antwortet unter `/api/mcp/assist`. Er liest die Zeitzone aus Home Assistant und nutzt sie für Marshal.

| Du siehst | Was du tust |
|---|---|
| Die Adresse zeigt auf `localhost` oder `127.0.0.1` | Der Assistent ändert sie auf `host.docker.internal`, den Host aus Sicht des Marshal-Containers, und sagt es. |
| Ein `.local`-Name wird nicht aufgelöst | Container lösen `.local`-Namen nicht auf. Gib die IP-Adresse ein. |
| Das Zertifikat wird nicht akzeptiert | Home Assistant nutzt ein selbstsigniertes Zertifikat, das Marshal nicht prüfen kann. Gib die `http://`-Adresse ein, zum Beispiel `http://10.0.0.20:8123`. |
| Das Token gehört keinem Administrator | Marshal braucht einen Administrator, um zu lesen, welche Entitäten du freigegeben hast. Erstelle das Token mit einem Administratorkonto. |
| Kein MCP-Server unter `/api/mcp/assist` | Füge in Home Assistant die Integration **Model Context Protocol** hinzu (ältere Versionen nennen sie **Model Context Protocol Server**), oder mach weiter und füge sie später hinzu. |

## 4. Modelle

Marshal braucht je ein Chat-Modell für zwei Stufen (fast, standard) und ein Embedding-Modell für das Gedächtnis. Stufen und Schlüssel stehen unter [Modelle einrichten](models-setup.md).

**Anbieter.** `Ollama` (Standard), `Anthropic` oder ein OpenAI-kompatibler Server (llama.cpp, vLLM, LM Studio).

| Wahl | Was passiert |
|---|---|
| Ollama, Standardadresse `http://ollama:11434` | `compose.yaml` bekommt einen Ollama-Container. Der Installer lädt die Modelle nach dem Assistenten, mit Fortschrittsanzeige. |
| Ollama oder ein anderer Server, den du betreibst | Gib seine Adresse ein. Der Assistent listet die gefundenen Modelle zur Auswahl. Ein Modell, das der Server nicht listet, löst eine Warnung aus. |
| Anthropic | Fragt nach einem API-Schlüssel (verdeckt eingegeben). Standard sind `claude-haiku-5-5` und `claude-sonnet-5-5`. Anthropic hat keine Embeddings, deshalb fragt der Assistent, wo das Gedächtnismodell läuft. |
| OpenAI-kompatibel | Fragt nach der Adresse, einem optionalen Schlüssel und danach, woher die Embeddings kommen: derselbe Server, das mitgelieferte Ollama oder ein anderer Server. Ein reiner Chat-Server kann keine Embeddings berechnen. |

Standard bei Ollama sind `qwen3:8b` (fast), `qwen3:30b` (standard) und `bge-m3` (Embeddings, mehrsprachig). Der Installer zeigt die Downloadgröße, etwa 26 GB für die drei, und warnt, wenn auf dem Datenträger, auf dem Docker seine Daten hält, weniger frei ist.

**Mit NVIDIA-GPU.** Der Installer erkennt sie, wenn Docker die `nvidia`-Runtime hat (NVIDIA Container Toolkit). Der Ollama-Container nutzt dann die GPU. Allein das Standardmodell ist ein Download von etwa 19 GB; bei einer kleinen GPU wähle ein kleineres Modell.

**Ohne NVIDIA-GPU.** Die Modelle laufen auf der CPU. Antworten sind langsam, Sprachantworten können eine Minute dauern. Der Assistent warnt nur und behält deine Wahl. Wähle **Continue**, um die Standards zu behalten, oder **Go back** und ein kleineres Modell oder einen Cloud-Anbieter wie Anthropic. AMD- und Intel-GPUs richtet der Installer nicht ein.

Bekannte Claude-Modelle bekommen `vision: true` und ihren Preis, damit die Kostenansicht funktioniert.

## 5. Wie du Marshal öffnest

Browser brauchen HTTPS zum Anmelden. Diese Frage legt fest, woher das HTTPS kommt. Home Assistant und andere Clients mit Token nutzen in jedem Fall unverschlüsseltes HTTP auf Port 8080. Ist 8080 auf dem Host belegt, fragt der Assistent nach einem anderen Host-Port.

| Wahl | HTTPS kommt von | Wähle es, wenn |
|---|---|---|
| **Only on my network** (Standard) | Marshal selbst, auf Port 8443, mit einem Zertifikat, das es erstellt und erneuert | Marshal zu Hause läuft, ohne Domain |
| **Through a domain** | Dem mitgelieferten Caddy-Container, mit öffentlichem Zertifikat | Du eine Domain besitzt, ihr DNS-Eintrag auf diesen Host zeigt und die Ports 80 und 443 aus dem Internet erreichbar sind |
| **Through a domain behind my existing reverse proxy** | Deinem Proxy | Du schon Traefik, nginx, Caddy oder Ähnliches betreibst |

Was der Browser zeigt:

- **Only on my network:** `https://<Adresse>:8443/` zeigt einmal pro Gerät eine Zertifikatswarnung, weil Marshal das Zertifikat selbst erstellt hat. Akzeptiere sie, oder installiere Marshals Root-Zertifikat auf dem Gerät, dann entfällt die Warnung. Passkeys funktionieren auf einer IP-Adresse nicht; melde dich mit dem Passwort an. Der Assistent fragt nach der Adresse im Zertifikat (erkannt; ändere sie, wenn ein VPN gewonnen hat) und nach dem HTTPS-Port (der erste freie ab 8443). Eine feste Adresse für den Host vermeidet ein neues Zertifikat bei einer Änderung. Siehe [TLS und Domains](tls-and-domains.md#marshals-eigenes-zertifikat) und die [Sicherheitshinweise](../concepts/security-model.md#der-installer-und-die-erste-anmeldung).
- **Through a domain:** `https://<Domain>/` zeigt ein normales Zertifikat, sobald Caddy es hat; das dauert eine Minute. Der Assistent warnt und bleibt stehen, wenn Port 80 oder 443 auf dem Host belegt ist. Marshal vertraut nur Caddys fester Adresse in einem Docker-Netzwerk, das der Installer festlegt.
- **Hinter einem vorhandenen Proxy:** Der Browser zeigt, was dein Proxy ausliefert. Der Assistent fragt nach der Domain (oder einer vollständigen `https://`-URL mit Pfad) und danach, wo der Proxy läuft, und setzt die vertrauenswürdige Adresse:

  | Der Proxy läuft | Marshal vertraut |
  |---|---|
  | Auf diesem Host (außerhalb von Docker) | Dem Gateway von Marshals Docker-Netzwerk. Mit Docker Desktop oder Rootless Docker kann jeder Client von Port 8080 wie das Gateway aussehen; nutze dort den mitgelieferten Caddy. |
  | In einem Docker-Container auf diesem Host | Dem Subnetz des Proxy-Netzwerks. Marshal tritt diesem Netzwerk bei. |
  | Auf einem anderen Rechner | Der IP-Adresse, die du eingibst. |

  Dein Proxy leitet an `marshal:8080` (Container) oder an den veröffentlichten Port (Host) weiter. Die Proxy-Konfiguration steht unter [Reverse Proxy](reverse-proxy.md).

Die Antwort setzt auch `notifications.publicUrl`, die Adresse in Push-Links.

## 6. Konfigurationseditor

Fragt: „Let admins change the configuration in the web UI?“ Standard: ja.

- **Ja:** `./config` wird beschreibbar eingehängt. Der Ordner gehört dir und deiner primären Gruppe, mit Gruppenschreibrecht, und der Marshal-Container bekommt diese Gruppe. Eine in der Weboberfläche gespeicherte Datei bleibt auf dem Host für dich bearbeitbar. So richtest du die meisten Dienste ein, nach denen der Installer nicht fragt. Siehe [Konfigurationseditor](../configuration/config-editor.md).
- **Nein:** `./config` wird schreibgeschützt eingehängt. Ändere Dateien auf dem Host; Marshal lädt sie neu oder braucht einen Neustart.

Bei einer Installation als root (nicht empfohlen) ist die Gruppe `1654`. `compose.yaml`, `secrets/` und `update.sh` werden nie in Marshal eingehängt.

## 7. Weitere Dienste

Optional. Wähle aus einer Liste; jede Wahl fragt nach der Adresse und, wo nötig, nach einem Secret:

| Dienst | Fragt nach |
|---|---|
| 3D-Drucker (Moonraker) | Name und Adresse, beliebig viele |
| Websuche (SearXNG) | Adresse. SearXNG muss JSON-Ergebnisse erlauben; der Assistent nennt die Einstellung |
| RSS (FreshRSS) | Adresse und Benutzer |
| Kalender (CalDAV) | Kontoname, Adresse, Benutzer |
| Notizen (Git-Repository) | Remote und Branch |
| Medienwünsche (Seerr), Serien (Sonarr), Filme (Radarr), Medienlinks (Jellyfin) | Adressen; Sonarr, Radarr und Jellyfin fügen Seerr hinzu |
| GitHub-Repositories (nur lesen) | `owner/name` und ein Name für das Modell |
| Proxmox VE (nur lesen) | Adresse, Token-ID, Zertifikats-Fingerabdruck |
| Single Sign-on (OpenID Connect) | Aussteller, Client-ID, Administratorgruppe. Nur mit Domain oder Proxy. Wird neben der lokalen Anmeldung ergänzt, die bleibt; der Assistent zeigt die Redirect-Adresse, die du bei deinem Anbieter eintragen musst |
| Anderer MCP-Server (HTTP) | ID, Adresse, optionales Token. Wird als nicht vertrauenswürdig nach `config/mcp/<id>.yaml` geschrieben: Was der Server liefert, gilt als Text Dritter. Siehe [eigene MCP-Server](../guides/integrations/custom-mcp-servers.md). Programme, die bei Bedarf gestartet werden (stdio), richtest du von Hand ein |
| Plugin-Schnellstart | Nichts. Kopiert ein Beispiel-Plugin und `marshal.d.ts` nach `config/plugins/`. Das Plugin bleibt ausstehend, bis ein Admin es liest und unter System > Konfiguration freigibt. Siehe [Plugins](../guides/integrations/plugins.md) |

Secrets werden verdeckt eingegeben und in `secrets/` gespeichert, je eine Datei, nie in `config/`.

Diese brauchen eine Anmeldung im Browser oder ein Gerät, das es erst später gibt, deshalb listet der Assistent sie nur mit einem Link: Mail-Konten, Musik, Displays, Webhooks (Uptime Kuma, Proxmox-Benachrichtigungen, Seerr) und der Coding-Executor. Das Ende wiederholt, was du gewählt hast und noch einen Schritt braucht.

## 8. Übersicht

Alle Antworten auf einem Bildschirm, ohne Secret-Werte. Ändere eine Zeile oder bestätige. Dann werden die Dateien geschrieben.

## Erneut starten, um Einstellungen zu ändern

Starte den Installer im Ordner einer Installation (`install.sh --dir <Ordner>` oder `marshal init` in einem Einmal-Container). Der Assistent beginnt mit den aktuellen Werten, zeigt ein Secret als beibehalten und ändert nur, was du änderst.

- Er kopiert zuerst `compose.yaml`, das Caddyfile und `config/` nach `backups/<Datum>-<Uhrzeit>/`. Schlägt die Kopie fehl, ändert er nichts.
- Er patcht `config/marshal.yaml` Schlüssel für Schlüssel, deshalb bleiben Kommentare und deine Änderungen erhalten. Was du in der Weboberfläche gesetzt hast, bleibt.
- Hast du `compose.yaml` bearbeitet, bleibt die Datei, wie sie ist. Die neue Version steht in `compose.yaml.new` mit den abweichenden Zeilen; führe sie zusammen und starte `docker compose up -d`. Der Assistent endet dann mit `3` und listet, was er nicht angewendet hat.
- Einen abgewählten Dienst entfernt er. Eine Ausnahme ist der Plugin-Schnellstart: Das Plugin kann deine Änderungen enthalten, deshalb bleibt es, und der Assistent sagt es.
- Installer und Installation müssen dieselbe Version haben. Führe nach einem neuen Release zuerst `./update.sh` aus.
- Er schließt auch ab, was ein früherer Lauf offen ließ, etwa einen Modell-Download.

## Ohne Fragen ausführen

Für Skripte gib alles nach `--` an:

```sh
sh install.sh --dir ./marshal --yes --secrets ./my-secrets -- --non-interactive --answers answers.yaml
```

`--secrets` ist ein Ordner mit einer Datei pro Secret (`anthropic_key`, `ha_token`, ...). Er wird schreibgeschützt eingehängt und nie verändert. Antworten kommen aus `answers.yaml` oder aus Optionen; fehlende Antworten nehmen den Standard, und fehlende Antworten ohne Standard beenden den Lauf mit `1` und einer Liste. Jede Antwort steht unter [`marshal init`](../reference/cli.md#fragen).

| Exit-Code von `install.sh` | Bedeutung |
|---|---|
| `0` | Alles funktioniert |
| `2` | Marshal läuft, mit offenen Problemen (am Ende gelistet, jedes mit seiner Lösung) |
| `1` | Das Setup ist fehlgeschlagen, oder Marshal läuft nicht |
| `130` | Du hast abgebrochen |

## Prüfen, ob es funktioniert

Die letzten Zeilen sagen „Marshal is running.“ und zeigen Links mit einem Setup-Code. Öffne einen, erstelle das Admin-Konto und sende eine Nachricht im **Chat**.

## Verwandte Seiten

::: cards
- [Schnellstart](../getting-started/quick-start.md)
- [Modelle einrichten](models-setup.md)
- [TLS und Domains](tls-and-domains.md)
- [Aktualisieren](upgrading.md)
- [`marshal init`](../reference/cli.md#marshal-init)
:::
