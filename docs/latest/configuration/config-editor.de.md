---
icon: fa-solid fa-pen-to-square
description: "Wie Admins die Dateien in /config in der Weboberfläche bearbeiten und was der Editor garantiert: Datei als Quelle der Wahrheit, Verlauf, Neustart ausstehend, Secrets."
---

# Konfigurationseditor

Admins bearbeiten die Dateien in `/config` in der Weboberfläche unter **System > Konfiguration**. Der Editor ändert die Dateien auf der Platte; es gibt keinen zweiten Speicher. Diese Seite beschreibt seine Regeln und seine API.

## Was du bearbeiten kannst

| Pfad | Typ | Editor | Wirkung eines Speicherns |
|---|---|---|---|
| `marshal.yaml` | `marshal` | Formular und Rohtext | Neustart ausstehend. Marshal liest die Datei nur beim Start. |
| `risk.yaml` | `risk` | Formular und Rohtext | Lädt sofort neu. |
| `satellites.yaml` | `satellites` | Formular und Rohtext | Lädt sofort neu. |
| `plugins.yaml` | `plugins` | Formular und Rohtext | Lädt sofort neu. |
| `mcp/*.yaml` | `mcp` | Formular und Rohtext | Lädt sofort neu. |
| `skills/<name>/**` | `skill` | Frontmatter-Formular von `SKILL.md`, Rohtext für alle Dateien | Lädt sofort neu. |
| `templates/*.md` | `template` | Frontmatter-Formular, Rohtext | Lädt sofort neu. |

`tasks/` ist nicht bearbeitbar: Marshal liest den Ordner nicht. Dateien in `plugins/<id>/` zeigt die Weboberfläche nur an: Du [gibst sie dort frei](../guides/integrations/plugins.md#ein-plugin-freigeben) und änderst sie auf der Platte. Du kannst Dateien der bearbeitbaren Typen anlegen und löschen. Das Löschen von `skills/<name>/SKILL.md` löscht den ganzen Skill-Ordner.

## Regeln

- **Die Datei ist die Quelle der Wahrheit.** Beim Speichern wird der Text geprüft und die Datei dann atomar ersetzt. Das Formular ändert nur die Zeilen, die du geändert hast; Kommentare, Reihenfolge der Schlüssel und Anführungszeichen bleiben erhalten. Teile, die ein Formular nicht sicher bearbeiten kann (Anker, Aliase, Tags, Dateien mit mehreren Dokumenten), sind nur im Rohtext bearbeitbar.
- **Dieselben Prüfungen wie beim Start.** Beim Speichern laufen die Validierungen des Dateityps, einschließlich der Suche nach Klartext-Secrets. Fehler nennen Schlüsselpfad und Zeile, nie einen Wert. Eine ungültige Datei wird nicht geschrieben.
- **Keine verlorenen Änderungen.** Jedes Lesen liefert die Version der Datei (ein SHA-256 ihrer Bytes, `absent` für eine fehlende Datei). Beim Speichern sendest du sie zurück. Hat sich die Datei dazwischen auf der Platte geändert, schlägt das Speichern mit `409 config.conflict` fehl und du lädst neu.
- **Neu laden.** Eine gespeicherte Datei eines neu ladenden Typs wird sofort neu geladen. Schlägt das fehl, bleibt die Datei gespeichert und die Antwort enthält `reloadError`; die bisherige Konfiguration bleibt aktiv (siehe [Neustart oder Neuladen](index.md#neustart-oder-neuladen)).
- **Neustart ausstehend.** Nach dem Speichern von `marshal.yaml` zeigt der Editor, welche Schlüssel von den Werten beim Start abweichen. Die Werte gelten nach einem Neustart. Ein Schlüssel, der durch eine `MARSHAL__`-Umgebungsvariable gesetzt ist, zeigt den Namen der Variable als Quelle und ist im Formular nicht bearbeitbar, weil die Variable gewinnt. Der Wert der Variable wird nie angezeigt.
- **Secrets.** `/config` enthält nur Secret-Namen, daher zeigt und speichert der Editor Namen. Ein Feld, das auf `Secret` endet, bietet die bekannten Secret-Namen an. Ein dort eingegebenes neues Secret wird über den Secret-Store als Instanz-Secret gespeichert; die Datei enthält nur seinen Namen, und weder eine Antwort noch ein Audit-Eintrag enthält den Wert. Ein Klartext-Secret in einem gespeicherten Text wird abgelehnt.
- **Kein Zugriff für das Modell.** Der Agent hat kein Werkzeug, das Konfiguration schreibt.

## Verlauf

Jedes Speichern, Anlegen, Löschen und Wiederherstellen kopiert zuerst die vorherige Datei nach `<data>/config-history`. Die Kopien gelten pro Datei (bei Skills pro Skill-Ordner). Marshal behält die neuesten `configEditing.historyLimit` Kopien jeder Datei und entfernt ältere bei jedem Speichern. Du kannst eine Kopie als Diff ansehen und als normales Speichern wiederherstellen; das erzeugt wieder eine eigene Kopie. Ein gelöschter Skill lässt sich genauso wiederherstellen.

## Nur lesen und Demo-Modus

Der Editor ist nur lesbar, mit angezeigtem Grund, wenn:

- `/config` nur lesend eingebunden ist (`:ro` in `compose.yaml`), oder
- der [Demo-Modus](marshal-yaml/demo.md) aktiv ist. Im Demo-Modus zeigt der Editor die Dateien, prüft Entwürfe und zeigt Diffs, speichert aber nie.

Binde `/config` als Verzeichnis mit Schreibrechten ein, um das Speichern zu aktivieren. Binde das Verzeichnis selbst ein, nicht einzelne Dateien, weil das Speichern die Datei atomar ersetzt. Der Installer fragt, ob er das tun soll ([die Frage](../installation/installer-questions.md#6-konfigurationseditor)), und gibt `config/` dann auch deiner Benutzergruppe mit Gruppenschreibrecht, sodass du und Marshal die Dateien bearbeiten könnt. Zum späteren Umstellen starte den Installer erneut oder ändere in `compose.yaml` `:ro` zu `:rw` und folge dem Kommentar über dieser Zeile.

```yaml [deploy/docker-compose.yml]
volumes:
  - ./config:/config
```

## Ablauf des Speicherns

Beim Speichern wird vor dem Schreiben geprüft und vor dem Ersetzen eine Kopie angelegt.

<!--@include: ../_diagrams/config-save.de.md-->

Jeder Schreibvorgang erzeugt einen Audit-Eintrag (`config.save`, `config.create`, `config.delete` oder `config.restore`) mit Pfad und geänderten Zeilen, nie mit Secret-Werten. Enthielt die alte Datei ein Klartext-Secret oder kein gültiges YAML, fehlen die geänderten Zeilen im Eintrag.

## Schlüssel

| Schlüssel | Typ | Standard | Beschreibung |
|---|---|---|---|
| `configEditing.historyLimit` | Ganzzahl, 1 bis 1000 | `50` | Kopien früherer Versionen, die pro Datei behalten werden. |

Der Start schlägt fehl, wenn der Wert außerhalb des Bereichs liegt.

## API

Alle Routen liegen unter `/api/v1`, brauchen den Scope `admin` und stehen im OpenAPI-Dokument. Ein Pfad hinter der Route ist der Dateipfad relativ zu `/config` mit normalen Schrägstrichen, zum Beispiel `skills/weather/SKILL.md`.

| Route | Zweck |
|---|---|
| `GET /config/files` | Bearbeitbare Dateien mit Typ, Version, `requiresRestart` und `reloadError`; `editable` und `blockedReason` (`demo`, `readOnly`). |
| `GET /config/files/{path}` | Text, Version (auch als `ETag`), `schema`, `values` und `rawOnlyPaths` für das Formular. |
| `PUT /config/files/{path}` | Text speichern. Sende `If-Match: "<version>"` zum Ersetzen oder `If-None-Match: *` zum Anlegen. |
| `PATCH /config/files/{path}` | Operationen `set`, `remove`, `append` und `add` auf Schlüsselpfade anwenden, mit `If-Match`. |
| `DELETE /config/files/{path}` | Datei löschen, mit `If-Match`. |
| `POST /config/validate/{path}` | Einen `text` oder eine Liste von `operations` prüfen, ohne zu speichern. Funktioniert auch bei gesperrtem Bearbeiten. |
| `GET /config/history/{path}` | Kopien im Verlauf auflisten, neueste zuerst. |
| `GET /config/history-entries/{id}/{path}` | Eine Kopie lesen. |
| `POST /config/restore/{id}/{path}` | Eine Kopie wiederherstellen, mit `If-Match` (die aktuelle Version, `absent` bei einer gelöschten Datei). |
| `GET /config/sources` | Woher jeder Schlüssel von `marshal.yaml` stammt (`default`, `file`, `variable`) und welche Schlüssel einen Neustart erwarten. |

`GET /config` meldet außerdem `editable` und `editBlockedReason`.

Ein Schreibvorgang liefert `{ path, version, reloadError, restartRequired }`. Fehler sind Problem-Dokumente mit einem `code`:

| Status | Codes |
|---|---|
| 400 | `config.invalid_path`, `config.invalid_request` |
| 404 | `config.not_found`, `config.not_editable` |
| 409 | `config.conflict`, `config.read_only`, `config.demo` |
| 422 | `config.invalid` (mit `errors[]` aus `path`, `line`, `column`, `message`), `config.raw_only` und weitere Ablehnungen von Patches |
| 428 | `config.precondition_required` (weder `If-Match` noch `If-None-Match`) |

## Verwandt

::: cards
- [Konfiguration](index.md)
- [Secrets-Referenz](secrets-reference.md)
- [`demo`](marshal-yaml/demo.md)
:::
