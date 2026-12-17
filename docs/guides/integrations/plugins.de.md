---
icon: fa-solid fa-puzzle-piece
description: "Gib Marshal mit einem Plugin neue Werkzeuge und Skills: ein kurzes Skript schreiben, prüfen, freigeben und verwenden."
---

# Ein Plugin schreiben

Gib Marshal mit einem Plugin neue Werkzeuge und Skills: ein kurzes Skript schreiben, prüfen, freigeben und verwenden.

## Die passende Art wählen

| Du brauchst | Nimm |
|---|---|
| Nur Anweisungen, mit Werkzeugen, die Marshal schon hat | Einen [Skill](../skills.md) |
| Ein paar HTTP-Anfragen an einen Dienst und eine knappe Antwort | Ein Plugin mit Skript (diese Seite) |
| Eine andere Sprache, Bibliotheken, gespeicherte Daten oder lange Arbeit | Ein [Container-Plugin](#ein-container-plugin-schreiben), also einen MCP-Server, den du betreibst |
| Code von jemandem, dem du nicht vertraust | Ein Container-Plugin, isoliert durch Docker |

Die Sandbox von Marshal begrenzt, was ein Skript erreicht. Sie ist die zweite Hürde und ersetzt nicht, dass du den Code vor der Freigabe liest.

## Bevor du anfängst

- Schreibzugriff auf `/config`.
- Ein Konto mit dem Scope `admin`, um das Plugin freizugeben.
- Für einen Dienst mit Token: ein Secret, das es enthält, siehe [Secrets](../secrets.md).

## Schritte

::: steps
1. **Kopiere die Vorlage**

   Kopiere [`templates/plugins/`](https://github.com/lGruenzweilHTL/marshal/tree/master/templates/plugins) in einen Ordner auf deinem Rechner. Das Plugin ist der Ordner `example`. Die Datei `marshal.d.ts` daneben gibt deinem Editor die Vervollständigung für das Objekt `marshal`.

   Für dein eigenes Plugin benennst du den Ordner um und trägst denselben Namen als `id` in `plugin.yaml` ein.

2. **Deklariere, was das Plugin darf**

   Bearbeite `plugin.yaml`: die Server, mit denen es spricht, die Einstellungen und die Werkzeuge. Deklariere so wenig wie möglich, denn genau diese Liste gibst du frei. Lass `tier` und `trustedOutput` weg, wenn du unsicher bist; die Standardwerte sind die vorsichtige Wahl. Siehe [Plugin-Format](../../configuration/plugins-format.md).

3. **Schreib die Funktionen**

   Exportiere aus `plugin.js` pro Werkzeug eine Funktion. Gib wenige benannte Werte zurück, nicht die ganze Antwort des Dienstes: Das Modell liest jedes Zeichen.

4. **Prüf den Ordner**

   ```sh
   docker run --rm -v "$PWD/example:/plugins/example:ro" <marshal-image> plugins validate /plugins/example
   ```

   Der Befehl zeigt, was das Plugin darf, oder jeden Fehler mit Datei, Zeile und Spalte.

5. **Installier es**

   Kopiere den Ordner nach `/config/plugins/example/`. Marshal schickt dir eine Benachrichtigung, dass das Plugin auf Freigabe wartet.

6. **Setz seine Werte**

   Trag URLs, Secret-Namen und Einstellungen in [`/config/plugins.yaml`](../../configuration/plugins-yaml.md) ein. Die Vorlage läuft ohne und meldet das Wetter von Wien, bis du `latitude` und `longitude` setzt.
:::

## Ein Plugin freigeben

1. Öffne **System > Konfiguration** und wähl das Plugin.
2. Lies **Was es darf**. Fetter Text markiert die Rechte, auf die du achten solltest.
3. Lies die Dateien und wähl dann **Freigeben**.

Die Werkzeuge sind ab der nächsten Nachricht verfügbar. Eine Freigabe gilt für genau die Dateien, die du gesehen hast. Nach jeder Änderung ist das Plugin inaktiv, bis du es wieder freigibst. Die Seite zeigt dann die Unterschiede und markiert geänderte Rechte. **Freigabe zurückziehen** schaltet das Plugin sofort aus.

### Was du prüfen solltest

- **Server:** Kennst du jede Adresse? Ein Plugin kann seine Argumente und die Antworten seiner Server an jeden Server auf der Liste senden.
- **Läuft ohne Nachfrage:** Ist jedes solche Werkzeug harmlos, auch wenn das Modell es irrtümlich aufruft?
- **Kann etwas ändern:** Braucht das Werkzeug mehr als `GET`?
- **Seinen Ergebnissen wird vertraut:** Können andere Text schreiben, der im Ergebnis landet? Dann darf ihm nicht vertraut werden.
- **Beschreibungen und Skills:** Beide kommen in den Prompt des Modells. Such nach Anweisungen, die nichts mit dem Plugin zu tun haben.
- **Code:** Ist er lesbar? Lehn Code ab, der verbirgt, was er tut.

## Prüfen, ob es funktioniert

1. Frag „Wie ist das Wetter zu Hause?“ Die Antwort nennt die Temperatur.
2. Öffne den Durchlauf unter **Durchläufe**. Er zeigt den Aufruf von `example.current`.

## Ein Container-Plugin schreiben

Ein Container-Plugin ist ein MCP-Server in seinem eigenen Container. Marshal startet und verwaltet ihn nicht.

1. Kopiere [`templates/container-plugin/`](https://github.com/lGruenzweilHTL/marshal/tree/master/templates/container-plugin) in einen Ordner `dice` neben deiner `docker-compose.yml`. Er enthält einen kleinen Python-Server, ein `Dockerfile`, einen Compose-Dienst und die Datei für Marshal.
2. Füg den Dienst aus `compose.yaml` deiner `docker-compose.yml` hinzu und starte ihn mit `docker compose up -d dice`.
3. Kopiere `dice.yaml` nach `/config/mcp/dice.yaml`. Marshal verbindet sich ohne Neustart.
4. Sag „Wirf zwei Würfel.“ Marshal fragt nach einer Bestätigung, denn Werkzeuge von MCP-Servern sind in der Bestätigungsstufe, bis eine [Risikoregel](../risk-rules.md) etwas anderes sagt.

Das Beispiel veröffentlicht keinen Port, nur Container desselben Compose-Netzwerks erreichen es also. Nutz für einen Server an einem anderen Ort eine Authentifizierung. Siehe [einen eigenen MCP-Server hinzufügen](custom-mcp-servers.md).

## Fehlerbehebung

| Problem | Ursache und Lösung |
|---|---|
| Das Plugin hat Fehler | Seine Seite listet sie mit Datei und Zeile. |
| „braucht Einstellungen“ | Eine URL, ein Secret-Name oder ein Pflichtwert fehlt. Die Seite zeigt die Zeilen für `plugins.yaml`. |
| `plugin.failed` | Das Skript hat einen Fehler geworfen. Das Log von Marshal nennt die Zeile. |
| `<id>.unavailable` | Der Server hat nicht geantwortet, sein Zertifikat wird nicht akzeptiert oder das Secret ist nicht gesetzt. |
| Das Plugin ist nach einer Änderung inaktiv | Jede Änderung braucht eine neue Freigabe. |
| Das Plugin ist aktiv, aber seine Werkzeuge fehlen | Eine andere Quelle verwendet seine Id, meist ein MCP-Server. Benenne eines von beiden um. |

## Verwandt

::: cards
- [Plugin-Format](../../configuration/plugins-format.md)
- [`plugins.yaml`](../../configuration/plugins-yaml.md)
- [Einen eigenen MCP-Server hinzufügen](custom-mcp-servers.md)
- [Sicherheitsmodell](../../concepts/security-model.md)
:::
