---
icon: fa-solid fa-circle-up
order: 70
description: "Aktualisiere Marshal auf eine neuere Version des Images."
---

# Aktualisieren

Aktualisiere Marshal auf eine neuere Version des veröffentlichten Images.

## Bevor du anfängst

- Ein aktuelles Backup von `/data` (mit `backups/` und `keys/`). Siehe [Backups und Wiederherstellung](../guides/backups-and-restore.md).
- Das Änderungsprotokoll der Version, auf die du wechselst ([CHANGELOG](https://github.com/lGruenzweilHTL/marshal/blob/master/CHANGELOG.md)).

## Schritte

Im Ordner mit deiner `docker-compose.yml`:

```sh
docker compose pull marshal
docker compose up -d
```

Für eine bestimmte Version änderst du vor dem Pull den Tag des `marshal`-Images in der Compose-Datei (zum Beispiel `ghcr.io/lgruenzweilhtl/marshal:0.2.0`). Baust du das Image aus einem Klon des Repositorys, führst du in `deploy/` `git pull` und `docker compose up -d --build` aus.

## Was beim Start passiert

Hat die Datenbank ausstehende EF-Core-Migrationen, kopiert Marshal zuerst die Datenbankdatei nach `/data/marshal.db.<yyyyMMddHHmmss>.bak` (nach einem WAL-Checkpoint) und wendet dann die Migrationen an. Das Log meldet `Copied database to ... before migrating` und `Applied N pending database migrations`. Migrationen gehen nur vorwärts; es gibt kein Downgrade. Das Gedächtnis wird neu eingebettet, wenn du das Embedding-Modell geändert hast.

Der Befehl `marshal tokens` führt denselben Migrationsschritt aus.

## Hinweise zu bestimmten Versionen

### Nach 0.1.0

- **Reverse Proxy:** Marshal vertraut weitergeleiteten Headern nur noch von Loopback und von den Adressen in `http.trustedProxies`. Ein Proxy in einem anderen Container oder auf einem anderen Host braucht vor dem Upgrade einen Eintrag, sonst scheitert die Anmeldung mit `auth.https_required`. Siehe [Dem Proxy vertrauen](reverse-proxy.md#dem-proxy-vertrauen).
- **Monitoring:** Das anonyme `GET /health` liefert nur noch den Status (dieselben HTTP-Codes). Monitore, die Prüfungen oder Warnungen daraus gelesen haben, lesen sie angemeldet aus `GET /api/v1/system/health`. Siehe [Health-Endpunkte](../reference/health-endpoints.md).
- **Anmeldung:** Lokale Anmeldungen sind pro IP-Adresse begrenzt und antworten mit `429`, wenn das Limit oder eine Kontosperre greift.

## Zurückrollen

1. Stoppe Marshal.
2. Checke die vorherige Version aus und baue neu.
3. Ersetze `marshal.db` durch die `.bak`-Datei von vor der Migration (oder ein nächtliches Backup).
4. Starte Marshal.

## Prüfen, ob es funktioniert

`docker compose logs marshal` zeigt einen sauberen Start, und `GET /health` ist nicht `unhealthy`. Aktualisiere nach Marshal auch die Home-Assistant-Integration aus derselben Version. Ihre Einrichtung prüft, ob Marshal API-Version 1 unterstützt.

## Verwandte Seiten

::: cards
- [Datenbankmigrationen](../development/database-migrations.md)
- [Unterstützte Versionen](../reference/supported-versions.md)
:::
