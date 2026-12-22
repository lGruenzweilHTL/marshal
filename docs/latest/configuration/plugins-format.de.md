---
icon: fa-solid fa-puzzle-piece
description: "Ein Plugin ist ein Ordner /config/plugins/<id>/ mit einer plugin.yaml, einem optionalen Skript plugin.js und optionalen Skills."
---

# Plugins (`plugins/*/plugin.yaml`)

Ein Plugin ist ein Ordner `/config/plugins/<id>/`, der Marshal Werkzeuge und Skills hinzufügt. Es ist inaktiv, bis ein Admin genau diese Dateien [freigibt](../guides/integrations/plugins.md#ein-plugin-freigeben). Marshal bemerkt neue und geänderte Dateien ohne Neustart.

| Datei | Pflicht | Zweck |
|---|---|---|
| `plugin.yaml` | ja | Was das Plugin darf. Diese Seite beschreibt sie. |
| `plugin.js` | bei Werkzeugen | Ein JavaScript-Modul, das pro Werkzeug eine Funktion exportiert. |
| `skills/<name>/SKILL.md` | nein | [Skills](skills-format.md), die mit dem Plugin laden. |

Ein Plugin braucht mindestens ein Werkzeug oder einen Skill. Andere Textdateien sind erlaubt und werden bei der Prüfung angezeigt. Die Grenzen sind 64 Dateien, 256 KB pro Datei und 1 MB insgesamt. Binärdateien, symbolische Links, Steuerzeichen, unübliche Zeilenumbrüche (ein einzelnes CR, U+2028, U+2029) und Zeichen, die die Textrichtung ändern, werden abgelehnt, weil sie Code vor dem Leser verstecken können.

## Beispiel

```yaml [/config/plugins/sunshade/plugin.yaml]
apiVersion: 1
id: sunshade
name: Sunshade
version: 1.0.0
description: Sunshades and awnings, position and wind protection

settings:
  maxWind: { type: number, default: 40, description: Wind speed in km/h above which shades stay in }

connections:
  api:
    auth: { type: header, name: Authorization, format: "Bearer {secret}" }

tools:
  status:
    description: Position of every sunshade.
    parameters: { type: object, properties: {} }
    tier: safe
  set:
    description: Moves one sunshade to a position in percent.
    parameters:
      type: object
      properties:
        name: { type: string }
        position: { type: integer, minimum: 0, maximum: 100 }
      required: [name, position]
    methods: [GET, POST]
```

## Schlüssel

| Schlüssel | Typ | Standard | Beschreibung |
|---|---|---|---|
| `apiVersion` | Ganzzahl | Pflicht | Version des Plugin-Formats. Unterstützt: `1`. |
| `id` | Zeichenkette | Pflicht | Entspricht `[a-z][a-z0-9]*` und dem Namen des Ordners. Auch der Namensraum der Werkzeuge. Ids mitgelieferter Plugins und [reservierte Namensräume](mcp-servers.md) werden abgelehnt. |
| `name` | Zeichenkette | Pflicht | Anzeigename, höchstens 60 Zeichen. |
| `version` | Zeichenkette | Pflicht | Dein Versionstext. Marshal zeigt ihn an und wertet ihn nie aus. |
| `description` | Zeichenkette | Pflicht | Eine Zeile über das Plugin, höchstens 300 Zeichen. Die [Werkzeugsuche](marshal-yaml/tools.md) findet damit die Werkzeuge. |
| `settings` | Map | `{}` | Werte, die der Benutzer setzen kann. |
| `connections` | Map | `{}` | Server, die das Skript erreichen darf. |
| `tools` | Map | `{}` | Werkzeuge nach Namen: Kleinbuchstaben, Ziffern und `_`. |

Unbekannte Schlüssel sind Fehler, ebenso Anker und Aliasse in YAML.

### `settings.<key>`

| Schlüssel | Typ | Standard | Beschreibung |
|---|---|---|---|
| `type` | `string`, `number`, `integer` oder `boolean` | Pflicht | Typ des Werts. |
| `description` | Zeichenkette | Pflicht | Was der Wert bewirkt. |
| `default` | wie `type` | keiner | Ohne Standard muss der Benutzer den Wert setzen. |

### `connections.<name>`

| Schlüssel | Typ | Standard | Beschreibung |
|---|---|---|---|
| `url` | `https`-URL | keiner | Legt den Server fest. Ohne sie setzt der Benutzer die URL in [`plugins.yaml`](plugins-yaml.md). |
| `auth.type` | `none`, `header`, `query` oder `basic` | `none` | Wie sich Marshal anmeldet. Der Benutzer nennt das Secret; das Skript sieht es nie. |
| `auth.name` | Zeichenkette | Pflicht bei `header` und `query` | Name des Headers oder des Query-Parameters. |
| `auth.format` | Zeichenkette | `{secret}` | Wert mit den Platzhaltern `{secret}` und `{settings.<key>}`. |

### `tools.<name>`

| Schlüssel | Typ | Standard | Beschreibung |
|---|---|---|---|
| `description` | Zeichenkette | Pflicht | Sagt dem Modell, was das Werkzeug tut und wann es passt. |
| `parameters` | JSON-Schema | Pflicht | Argumente, mit `type: object`. Ein ungültiges Schema ist ein Fehler. |
| `tier` | `safe` oder `confirm` | `confirm` | Standard-[Stufe](../concepts/risk-and-confirmation.md). `risk.yaml` kann sie ändern. |
| `trustedOutput` | Wahrheitswert | `false` | Nur `true`, wenn Ergebnisse nie Text enthalten, den andere schreiben können. Sonst gilt der Durchlauf als [tainted](../concepts/untrusted-content.md). |
| `methods` | Liste | `[GET]` | HTTP-Methoden, die das Werkzeug senden darf: `GET`, `POST`, `PUT`, `PATCH`, `DELETE`. |
| `persists` | Wahrheitswert | `false` | Setz es, wenn das Werkzeug etwas ändert, das Marshal später liest. Immer `true`, wenn `methods` mehr als `GET` enthält. |
| `fillers` | `de`, `en` | keiner | Kurzer Satz, der gesprochen wird, während das Werkzeug läuft. |

## Das Skript

`plugin.js` exportiert pro Werkzeug eine Funktion mit dem Namen des Werkzeugs. Sie bekommt die Argumente und das Objekt `marshal` und gibt das Ergebnis als Text zurück oder als Wert, den Marshal als JSON schreibt.

```js [/config/plugins/sunshade/plugin.js]
export function status(args, marshal) {
  const response = marshal.http.get('api', 'shades');
  if (!response.ok) marshal.fail('unavailable', `The bridge answered ${response.status}.`);
  return response.json().map(shade => ({ name: shade.name, position: shade.position }));
}

export function set(args, marshal) {
  marshal.http.request('api', { method: 'POST', path: 'move', json: args });
  return 'The shade is moving.';
}
```

| `marshal` | Beschreibung |
|---|---|
| `http.get(connection, path, options?)` | Sendet eine `GET`-Anfrage. Optionen: `query`, `accept`. |
| `http.request(connection, options)` | Sendet eine Anfrage. Optionen: `method`, `path`, `query`, `accept` und eine von `json`, `form`, `text`. |
| `settings` | Werte der deklarierten Einstellungen. |
| `language`, `timeZone` | `de` oder `en`, und der IANA-Name der Zeitzone des Benutzers. |
| `now()` | Aktuelle Zeit in der Zeitzone des Benutzers als Text nach ISO 8601, zum Beispiel `2026-12-17T20:07:04+01:00`. Für Millisekunden nimm `Date.now()`. |
| `log(text)` | Schreibt eine Zeile ins Log von Marshal. |
| `fail(code, message)` | Beendet den Aufruf mit dem Fehler `<id>.<code>`. |

Eine Antwort hat `status`, `ok`, `contentType`, `text()` und `json()`. Weiterleitungen folgt Marshal nicht. Ein gescheitertes `GET` wiederholt Marshal bis zu zweimal, andere Methoden nie.

Der Vorlagenordner enthält eine TypeScript-Definition, [`marshal.d.ts`](https://github.com/lGruenzweilHTL/marshal/blob/master/templates/plugins/marshal.d.ts), für die Vervollständigung in deinem Editor.

### Was ein Skript nicht kann

- Etwas anderes als seine Verbindungen erreichen: kein `fetch`, keine Dateien, Prozesse, Timer, Umgebungsvariablen oder weiteren Pakete. Pfade können die URL der Verbindung nicht verlassen.
- Ein Secret, seinen Namen oder den Header zur Anmeldung sehen.
- `import`, `async`, `await`, Generatorfunktionen, BigInt, `eval` oder WebAssembly verwenden.
- Werte zwischen Aufrufen behalten. Jeder Aufruf beginnt von vorn.

### Grenzen

Marshal legt diese Grenzen für jeden Aufruf fest:

| Was | Grenze |
|---|---|
| Dauer eines Aufrufs, samt Warten | 30 Sekunden |
| Dauer einer Anfrage | 10 Sekunden |
| Anfragen pro Aufruf | 20 |
| Größe einer Antwort | 5 MB |
| Größe des Ergebnisses | 256 KB |
| Speicher | 64 MB insgesamt, freigegebener Speicher zählt mit |
| Anweisungen | 5 Millionen |
| Gleichzeitige Aufrufe aller Plugins | 4 |

### Fehler

| Code | Bedeutung |
|---|---|
| `<id>.unavailable` | Ein Server hat nicht geantwortet, oder ein Secret fehlt. |
| `<id>.<code>` | Dein Skript hat `marshal.fail` aufgerufen. |
| `plugin.failed` | Das Skript hat einen Fehler geworfen. Das Log nennt Plugin, Werkzeug und Zeile. |
| `plugin.limit` | Der Aufruf hat eine Grenze erreicht. |
| `plugin.output_too_large` | Das Ergebnis ist größer als 256 KB. |

Das Modell sieht die Meldung von `marshal.fail` nur bei Werkzeugen mit `trustedOutput: true`. Bei allen anderen sieht es den Code, damit eine Webseite nicht über einen Fehler mit dem Modell sprechen kann.

## Validierung

`marshal plugins validate <dir>` prüft einen Ordner, ohne Marshal zu starten ([Kommandozeile](../reference/cli.md#marshal-plugins-validate)). Die Seite des Plugins unter **System > Konfiguration** zeigt dieselben Fehler mit Datei, Zeile und Spalte.

## Verwandt

::: cards
- [Ein Plugin schreiben](../guides/integrations/plugins.md)
- [`plugins.yaml`](plugins-yaml.md)
- [MCP-Server](mcp-servers.md)
:::
