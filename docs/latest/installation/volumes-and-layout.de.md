---
icon: fa-solid fa-hard-drive
order: 20
description: "Was in /config und /data liegt und was du sichern musst."
---

# Volumes und Aufbau

Was im Installationsordner, in `/config` und in `/data` liegt und was du sichern musst.

## Der Installationsordner

`install.sh` legt diesen Ordner auf dem Host an. Marshal selbst sieht nur `config/`.

| Pfad | Inhalt |
|---|---|
| `compose.yaml` | Die Dienste, Ports und Mounts. An eine Image-Version gepinnt |
| `config/` | Eingehängt unter `/config` |
| `secrets/` | Eine Datei pro Secret, Modus 600, als Docker-Secrets an Marshal gegeben. Nie als Ordner eingehängt |
| `update.sh` | Das [Update-Skript](upgrading.md) des installierten Releases |
| `caddy/Caddyfile` | Nur mit einer Domain und dem mitgelieferten Caddy |
| `backups/<Datum>-<Uhrzeit>/` | Kopien von `compose.yaml`, `config/` und den Proxy-Dateien, vor jedem Update oder jeder Änderung der Einstellungen |
| `compose.yaml.new` | Nur nach einem Update oder einer Änderung der Einstellungen, wenn du `compose.yaml` bearbeitet hattest: die neue Version zum Zusammenführen |

Sichere auch diesen Ordner: `secrets/` ist nicht im nächtlichen Backup.

## `/config`

Von Hand bearbeitet, git-tauglich, ohne Secrets. Der Installer fragt, ob Admins es in der Weboberfläche ändern dürfen ([Konfigurationseditor](../configuration/config-editor.md)): ja (Standard) hängt es beschreibbar ein und teilt es mit deiner Benutzergruppe, nein hängt es schreibgeschützt ein. Marshal beobachtet es: Risikoregeln, Satellitenprofile, Skills, Templates, Aufgaben, Plugins und MCP-Server laden ohne Neustart neu. Modelle, Authentifizierung und die meisten Abschnitte von `marshal.yaml` brauchen einen Neustart. Ein Neuladen, das die Validierung nicht besteht, behält die vorherige Konfiguration und protokolliert den Fehler.

| Pfad | Inhalt |
|---|---|
| `marshal.yaml` | Konfiguration der Instanz |
| `risk.yaml` | Risikoregeln |
| `satellites.yaml` | Profile pro Satellit |
| `plugins.yaml` | Einstellungen von Plugins |
| `plugins/` | Plugins, je ein Ordner |
| `mcp/` | MCP-Server-Dateien, eine pro Server |
| `skills/` | Skills (`SKILL.md`) |
| `templates/` | Agent-Templates |
| `tasks/` | Aufgabendateien. Marshal liest diesen Ordner nicht; der Installer legt ihn nicht mehr an |

Der Konfigurationsscanner weist Secrets im Klartext in jeder Datei hier ab. Siehe [Secrets](../guides/secrets.md).

## `/data`

Alles, was Marshal speichert. Sichere dieses Volume.

| Pfad | Inhalt |
|---|---|
| `marshal.db` | SQLite-Datenbank |
| `marshal.db.<yyyyMMddHHmmss>.bak` | Kopie vor ausstehenden Migrationen ([Aktualisieren](upgrading.md)) |
| `keys/` | ASP.NET-Data-Protection-Schlüssel. Sie entschlüsseln die Secrets in der Datenbank |
| `backups/<stamp>/` | Nächtliches Backup: Kopie der Datenbank, `keys`, Gedächtnisexporte (NDJSON) |
| `artifacts/` | Artefaktdateien |
| `snapshots/` | Drucker-Snapshots |
| `notes/` | Git-Repository der Notizen (ein Klon, wenn `notes.remote` gesetzt ist) |
| `tls/` | Marshals eigenes HTTPS-Zertifikat und sein Root, mit privaten Schlüsseln (nur mit `http.localCertificate`). Modus 700 |
| `cache/renditions/` | Verzichtbarer Cache gerenderter 3D-Seiten (höchstens 512 MB) |

> [!IMPORTANT]
> Ohne `/data/keys` lassen sich die Secrets in der Datenbank nicht entschlüsseln. Das nächtliche Backup enthält die Schlüssel.

## Nächtliches Backup

Die Systemaufgabe `maintenance.backupSchedule` (Standard `0 3 * * *`, in der Zeitzone des Eigentümers) schreibt ein SQLite-Online-Backup, kopiert `keys` und exportiert das Gedächtnis. `maintenance.backupCopies` (Standard 7) Kopien bleiben erhalten. Die Backups liegen in `/data`, also auf demselben Datenträger wie alles andere, kopiere sie also auch vom Host weg. Siehe [Backups und Wiederherstellung](../guides/backups-and-restore.md).

## Überschreiben per Umgebung

`MARSHAL__Paths__Config`, `MARSHAL__Paths__Data` und `MARSHAL__Paths__Secrets` verlegen die Verzeichnisse.

## Verwandte Seiten

::: cards
- [Referenz des Datenverzeichnisses](../reference/data-directory.md)
- [Docker Compose](docker-compose.md)
:::
