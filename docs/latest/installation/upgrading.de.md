---
icon: fa-solid fa-circle-up
order: 70
description: "Aktualisiere Marshal auf eine neuere Version des Images."
---

# Aktualisieren

Aktualisiere Marshal auf eine neuere Version des veröffentlichten Images mit einem Befehl, `./update.sh`: Es sichert, wendet Konfigurationsänderungen an, prüft, ob die neue Version gesund ist, und rollt zurück, wenn nicht.

## Bevor du anfängst

- Eine Installation, die mit [`install.sh`](docker-compose.md#installationsskript) oder `marshal init` entstanden ist: ein Ordner mit `compose.yaml`, `config/` und `update.sh`, dessen `marshal`-Image einen Versions-Tag wie `:0.2.0` hat (nicht `:latest`). Andere Setups nutzen die [manuellen Schritte](#von-hand-aktualisieren).
- Marshal läuft: Das Backup läuft im Container.
- `curl` und Docker mit Compose auf dem Host.
- Das Änderungsprotokoll der Version, auf die du wechselst ([CHANGELOG](https://github.com/lGruenzweilHTL/marshal/blob/master/CHANGELOG.md)). Das Skript zeigt es auch an.

## Mit update.sh aktualisieren

Im Installationsordner:

```sh
./update.sh
```

::: steps
1. **Es wählt das Release.** Es liest die Version aus dem Image-Tag des Dienstes `marshal` in `compose.yaml` und nimmt das neueste Release mit derselben Hauptversion. `--to <Version>` wählt ein anderes Release. Ein Release mit höherer Hauptversion braucht `--major`; ohne die Option nennt das Skript es und aktualisiert innerhalb deiner Hauptversion. Läuft schon das neueste Release, sagt es das und tut nichts.
2. **Es holt das Skript dieses Releases.** Unterscheidet sich das `update.sh` des Ziel-Releases von dem, das du gestartet hast, macht es mit diesem weiter, sodass auch eine ältere Installation die Schritte bekommt, die das neue Release braucht. Dein eigenes `update.sh` wird nach einem erfolgreichen Update durch das neue ersetzt.
3. **Es zeigt das Änderungsprotokoll** aller Releases dazwischen und fragt nach. `--yes` überspringt die Frage.
4. **Es holt das neue Image und sichert.** Schlägt der Pull fehl, ändert sich nichts. Dann führt es [`marshal backup`](../reference/cli.md#marshal-backup) im laufenden Container aus (`/data/backups/<Zeitstempel>-pre-<Version>`) und kopiert `compose.yaml` und `config/` nach `backups/<Zeitstempel>/` im Installationsordner. Schlägt das Backup fehl, bricht das Skript ab, ohne etwas zu ändern.
5. **Es migriert die Konfiguration.** Ein Einmal-Container des neuen Images führt [`marshal migrate-config`](../reference/cli.md#marshal-migrate-config) auf `config/` aus: Umbenannte Schlüssel und andere Änderungen werden angewendet, Kommentare bleiben, und das Ergebnis wird wie beim Start geprüft. Secret-Dateien in `secrets/` fasst es nie an.
6. **Es wechselt.** Es ändert nur den Image-Tag in `compose.yaml`, führt `docker compose up -d` aus und wartet bis zu drei Minuten, bis `GET /health` gesund antwortet.
7. **Es meldet** die neue Version und wo die Backups liegen.
:::

| Option | Wirkung |
|---|---|
| `--to <Version>` | Auf dieses Release aktualisieren. Updates gehen nur vorwärts. |
| `--major` | Ein Release mit höherer Hauptversion erlauben. |
| `--yes` | Nicht nach Bestätigung fragen. |
| `--rollback` | Zu den Dateien des letzten Updates zurückgehen (siehe unten). |

Das Skript zeigt jeden Docker-Befehl an, bevor es ihn ausführt, und stellt seine Ausgabe wie der Einrichtungsassistent dar (`NO_COLOR` schaltet die Farben ab).

### Wenn das Update fehlschlägt

Schlägt die Konfigurationsmigration, der Pull, der Start oder die Gesundheitsprüfung fehl, oder drückst du nach der ersten Änderung Strg+C, setzt das Skript `compose.yaml` und `config/` aus `backups/<Zeitstempel>/` zurück, startet die alte Version wieder und sagt, was fehlgeschlagen ist.

Eine neue Version kann die Datenbank ändern, bevor sie fehlschlägt: Beim Start wendet Marshal ausstehende Datenbankmigrationen an. Zeigt das Log `Applied N pending database migrations`, gibt das Skript die Schritte aus, um die Datenbank aus dem Backup vor dem Wechsel wiederherzustellen. Stelle sie nur wieder her, wenn die alte Version mit der migrierten Datenbank nicht sauber läuft, denn Migrationen gehen nur vorwärts. Siehe [Backups und Wiederherstellung](../guides/backups-and-restore.md).

Um nach einem erfolgreichen Update zurückzugehen, führe `./update.sh --rollback` aus. Es stellt die Dateien des neuesten `backups/<Zeitstempel>/` wieder her, startet diese Version und gibt dieselben Datenbankschritte aus. Wähle dafür den Backup-Ordner `<Zeitstempel>-pre-<Version>` in `/data/backups`.

## Von Hand aktualisieren

Nutze das, wenn du kein `update.sh` hast oder das Image selbst baust. Mach vorher ein Backup (`docker compose exec marshal marshal backup`).

Im Ordner mit deiner Compose-Datei:

```sh
docker compose pull marshal
docker compose up -d
```

Für eine bestimmte Version änderst du vor dem Pull den Tag des `marshal`-Images in der Compose-Datei (zum Beispiel `ghcr.io/lgruenzweilhtl/marshal:0.2.0`). Lies die Hinweise zu den Versionen dazwischen und wende die dort genannten Konfigurationsänderungen selbst an. Baust du das Image aus einem Klon des Repositorys, führst du in `deploy/` `git pull` und `docker compose up -d --build` aus.

## Was beim Start passiert

Hat die Datenbank ausstehende EF-Core-Migrationen, kopiert Marshal zuerst die Datenbankdatei nach `/data/marshal.db.<yyyyMMddHHmmss>.bak` (nach einem WAL-Checkpoint) und wendet dann die Migrationen an. Das Log meldet `Copied database to ... before migrating` und `Applied N pending database migrations`. Migrationen gehen nur vorwärts; es gibt kein Downgrade. Das Gedächtnis wird neu eingebettet, wenn du das Embedding-Modell geändert hast.

Der Befehl `marshal tokens` führt denselben Migrationsschritt aus.

## Hinweise zu bestimmten Versionen

### Nach 0.1.0

- **Reverse Proxy:** Marshal vertraut weitergeleiteten Headern nur noch von Loopback und von den Adressen in `http.trustedProxies`. Ein Proxy auf dem Docker-Host (über den veröffentlichten Port, also vom Gateway des Compose-Netzes), in einem Container oder auf einem anderen Rechner braucht vor dem Upgrade einen Eintrag, sonst scheitert die Anmeldung mit `auth.https_required`. Siehe [Dem Proxy vertrauen](reverse-proxy.md#dem-proxy-vertrauen).
- **Monitoring:** Das anonyme `GET /health` liefert nur noch den Status (dieselben HTTP-Codes). Monitore, die Prüfungen oder Warnungen daraus gelesen haben, lesen sie angemeldet aus `GET /api/v1/system/health`. Siehe [Health-Endpunkte](../reference/health-endpoints.md).
- **Anmeldung:** Lokale Anmeldungen sind pro IP-Adresse begrenzt und antworten mit `429`, wenn das Limit oder eine Kontosperre greift.

## Von Hand zurückrollen

`./update.sh --rollback` erledigt die Schritte 1 und 2 für dich.

1. Stoppe Marshal.
2. Setze den vorherigen Image-Tag in der Compose-Datei (oder checke die vorherige Version des Repositorys aus und baue neu).
3. Ersetze `marshal.db` durch die `.bak`-Datei von vor der Migration (oder ein Backup aus `/data/backups`).
4. Starte Marshal.

## Prüfen, ob es funktioniert

`docker compose logs marshal` zeigt einen sauberen Start, und `GET /health` ist nicht `unhealthy`. Aktualisiere nach Marshal auch die Home-Assistant-Integration aus derselben Version. Ihre Einrichtung prüft, ob Marshal API-Version 1 unterstützt.

## Verwandte Seiten

::: cards
- [Backups und Wiederherstellung](../guides/backups-and-restore.md)
- [Konfigurationsmigrationen](../development/config-migrations.md)
- [Datenbankmigrationen](../development/database-migrations.md)
- [Unterstützte Versionen](../reference/supported-versions.md)
:::
