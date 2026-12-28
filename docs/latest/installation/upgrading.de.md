---
icon: fa-solid fa-circle-up
order: 70
description: "Aktualisiere Marshal auf eine neuere Version des Images."
---

# Aktualisieren

Aktualisiere Marshal auf eine neuere Version des veröffentlichten Images mit einem Befehl, `./update.sh`: Es sichert, wendet Konfigurationsänderungen an, prüft, ob die neue Version gesund ist, und rollt zurück, wenn nicht.

> [!IMPORTANT]
> Du kommst von 0.2.0? Lies [von 0.2.0 auf 0.3.0 aktualisieren](#von-020-auf-030-aktualisieren): ein neuer Port, ein Setup-Code und eine geänderte Home-Assistant-Adresse.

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

### Von 0.3.0 auf 0.4.0 aktualisieren

Führe `./update.sh` aus. Außer der üblichen Bestätigung fragt es nichts. Prüfe danach Folgendes:

- **Passkeys.** In 0.3.0 konnte jedes API-Token einen hinzufügen. Öffne die Sicherheitsseite und entferne jeden Passkey, den du nicht kennst.
- **Geräteaktionen.** Nachdem Marshal nicht vertrauenswürdige Inhalte gelesen hat, etwa eine E-Mail oder eine Webseite, [fragen Geräteaktionen zuerst nach](../concepts/untrusted-content.md).
- **MCP-Freigaben**, die während des Updates gewartet haben, müssen neu angefordert werden.
- **Executor-Host.** Aktualisiere ihn ebenfalls. Die Sandbox läuft jetzt als Benutzer des Hosts, die Repositories und Worktrees müssen also diesem Benutzer gehören (uid 1654 im Image).

### Von 0.2.0 auf 0.3.0 aktualisieren

Führe `./update.sh` im Installationsordner aus. Es erledigt alles Folgende ohne weitere Fragen (nur die übliche Bestätigung „Update Marshal?“; `--yes` überspringt sie). Es sichert zuerst, du kannst also [zurückrollen](#wenn-das-update-fehlschlägt).

**Was sich für dich ändert**

- **Das erste Admin-Konto braucht einen Setup-Code.** Hast du das Konto schon erstellt, ändert sich nichts: `update.sh` sagt „The admin account exists already“ und gibt keinen Code aus. Hast du es noch nicht, gibt es einen Code und einen Link aus, der ihn enthält. Ein neuer Code: `docker compose exec marshal marshal setup-code`. Warum: [Sicherheitshinweise](../concepts/security-model.md#der-installer-und-die-erste-anmeldung).
- **Port 8443 kommt dazu (LAN-Installationen).** Eine Installation ohne Domain oder Proxy bekommt HTTPS von Marshal selbst unter `https://<Adresse>:8443/`. Port 8080 bleibt, Home Assistant funktioniert also ohne Änderung weiter. Dein Browser warnt einmal pro Gerät vor dem Zertifikat ([TLS und Domains](tls-and-domains.md#marshals-eigenes-zertifikat)). Die Anmeldung klappt nur über HTTPS; über `http://...:8080` war sie nie möglich.
- **Hinter einer Domain oder einem Proxy bleibt alles.** Die vertrauenswürdigen Proxys, die öffentliche URL und der Passkey-Name bleiben, wie sie sind. Es kommt kein HTTPS-Port dazu.
- **Die MCP-Adresse von Home Assistant ändert sich** in `config/mcp/ha.yaml` von `/api/mcp` auf `/api/mcp/assist` (siehe unten).
- **Modelle und Antworten.** Claude-Antworten werden nicht mehr bei 1.024 Tokens abgeschnitten, und `contextLength` erreicht Ollama.
- Der Konfigurationsordner bleibt schreibgeschützt. Starte den Installer erneut, um [den Konfigurationseditor einzuschalten](installer-questions.md#6-konfigurationseditor).

**Eine bearbeitete `compose.yaml` bleibt.** `update.sh` überschreibt sie nie. Es ändert nur die Image-Zeile. Das neue Layout steht in `compose.yaml.new`, und `config/marshal.yaml` bleibt unberührt, damit kein HTTPS-Link versprochen wird, der nicht veröffentlicht ist. So schließt du ab:

::: steps
1. **Unterschied ansehen.** `diff compose.yaml compose.yaml.new`
2. **Übernimm, was du brauchst** (den Port `8443`, die Log-Einstellungen) in `compose.yaml`.
3. **Setze zwei Schlüssel** in `config/marshal.yaml`, die die Meldung des Updates nennt: `http.localCertificate` (`enabled: true`, die Namen und Adressen des Hosts, `port: 8443`) und `notifications.publicUrl` (`https://<Adresse>:8443/`).
4. **Anwenden:** `docker compose up -d`
:::

**Port 8443 ist belegt.** Das Update läuft weiter. Das neue Layout wird ohne HTTPS geschrieben, und die Meldung sagt es. Gib den Port frei und starte dann den Installer der neuen Version im Ordner: `curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/download/v<x.y.z>/install.sh | sh -s -- --dir <Ordner>`. Er fragt auf Wunsch nach einem anderen Port. Bis dahin ist in einer LAN-Installation keine Anmeldung im Browser möglich, erledige das also bald.

**Exit-Code `0` auch mit offenen Problemen.** Ist die neue Version gesund, testet `update.sh` die Links, führt [`marshal check`](../reference/cli.md#marshal-check) aus und gibt aus, was noch nicht funktioniert, jeweils mit Lösung. Das sind Warnungen: Sie rollen das Update nie zurück, und das Skript endet trotzdem mit `0`. Lies den Teil „Open problems“ der Zusammenfassung. Ein typischer Eintrag ist ein Modell, das Ollama noch nicht geladen hat.

**Was ein Rollback wiederherstellt.** `./update.sh --rollback` (und ein automatischer Rollback nach einem fehlgeschlagenen Update) stellt `compose.yaml`, `config/` und die Proxy-Dateien aus `backups/<Zeitstempel>/` wieder her und entfernt nur die Dateien, die das Update angelegt hat. Dateien, die du hinzugefügt hast, bleiben. Es stellt die Datenbank **nicht** wieder her: 0.3.0 fügt eine Spalte für den Setup-Code hinzu, und 0.2.0 startet damit. Läuft die alte Version nicht sauber, gibt das Skript die Schritte aus, um die Datenbank aus dem davor erstellten Backup wiederherzustellen. Der Zertifikatsordner `/data/tls` bleibt im Datenvolume.

**Home Assistant: nur freigegebene Entitäten.** In Home Assistant 2026.12 bietet die MCP-Integration unter `/api/mcp` „All LLM APIs“ an. Mit dem Token eines Administrators konnte das Modell dann jede Aktion auf jeder Entität ausführen, auch auf Entitäten, die du nicht für Assist freigegeben hast (ein nicht freigegebenes Schloss ließ sich öffnen), und Einstellungen ändern. Die Migration setzt eine `/api/mcp`-Adresse des Servers `ha` in `config/mcp/*.yaml` auf `/api/mcp/assist`, das nur die Assist-Werkzeuge für freigegebene Entitäten und Skripte bietet. Was sich ändert:

- Das Modell sieht Werkzeuge wie `homeassistant__call_action`, `config__*` und `automation__*` nicht mehr. Hast du dich darauf verlassen, sind sie mit Absicht weg.
- Entitäten, die du nicht für Assist freigegeben hast, lassen sich nicht mehr steuern. Gib sie in Home Assistant frei (Einstellungen, Sprachassistenten, Freigeben), wenn du sie willst.
- Home Assistant vor 2026.9 hat diese Adresse nicht. Marshal nutzt dann `/api/mcp`, zeigt die Gesundheitswarnung `ha.mcp_not_exposed_only` und fragt nach, wenn ein Aufruf kein erkennbares Ziel hat.

Um bewusst zurückzugehen, setze `url` in `config/mcp/ha.yaml` auf `http://<Home Assistant>:8123/api/mcp` und starte Marshal neu. Marshal behält diese Adresse und zeigt keine Warnung. Kenne das Risiko: Das Modell sieht die administrativen Werkzeuge deines Home Assistant, und das Token eines Administrators kann sie nutzen. Marshal fragt nach, wenn ein Aufruf ein Ziel hat, das es nicht auflösen kann, und bei anderen Werkzeugen als `intent__*` mit Namen, Bereichen oder Domains, aber ein bestätigter Aufruf läuft mit vollen Rechten. Gib lieber die Entitäten frei, die du brauchst.

### Nach 0.1.0

- **Reverse Proxy:** Marshal vertraut weitergeleiteten Headern nur noch von Loopback und von den Adressen in `http.trustedProxies`. Ein Proxy auf dem Docker-Host (über den veröffentlichten Port, also vom Gateway des Compose-Netzes), in einem Container oder auf einem anderen Rechner braucht vor dem Upgrade einen Eintrag, sonst scheitert die Anmeldung mit `auth.https_required`. Siehe [Dem Proxy vertrauen](reverse-proxy.md#dem-proxy-vertrauen).
- **Monitoring:** Das anonyme `GET /health` liefert nur noch den Status (dieselben HTTP-Codes). Monitore, die Prüfungen oder Warnungen daraus gelesen haben, lesen sie angemeldet aus `GET /api/v1/system/health`. Siehe [Health-Endpunkte](../reference/health-endpoints.md).
- **Anmeldung:** Lokale Anmeldungen sind pro IP-Adresse begrenzt und antworten mit `429`, wenn das Limit greift.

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
