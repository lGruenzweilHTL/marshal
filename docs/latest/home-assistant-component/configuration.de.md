---
icon: fa-solid fa-sliders
order: 20
description: "Die Integration wird über einen Config Flow mit zwei Feldern eingerichtet und hat erneute Anmeldung, Neukonfiguration, eine Option und eine Diagnose."
---

# Die Home-Assistant-Komponente konfigurieren

Die Integration wird über einen Config Flow mit zwei Feldern eingerichtet. Sie hat einen Schritt zur erneuten Anmeldung, einen Schritt zum Neukonfigurieren, eine Option und eine Diagnose.

## Felder des Config Flows

| Feld | Beschreibung |
|---|---|
| URL | Adresse von Marshal, zum Beispiel `http://marshal.local:8080`. Muss `http://` oder `https://` sein. Nimm im Netzwerk die unverschlüsselte HTTP-Adresse: Die Integration kann kein Zertifikat akzeptieren, dem Home Assistant nicht vertraut, etwa Marshals eigenes. Nimm das Pfadpräfix mit auf, wenn Marshal unter einem läuft (`http.pathBase`). Ein Schrägstrich am Ende, Query und Fragment werden entfernt. |
| API-Token | Ein API-Token von Marshal mit dem Scope `conversation:write` (Assist), dazu `aitasks:write` (AI-Task-Entität) und die `stats:`-Scopes (Sensoren und Kalender). Das Preset `home-assistant` wählt alle aus. Ohne `aitasks:write` scheitern AI-Tasks; ohne einen `stats:`-Scope fehlen die zugehörigen Sensoren. |

Bevor der Flow den Eintrag anlegt, prüft er der Reihe nach:

1. `GET /api/versions` listet die API-Version `1.0`.
2. `GET /api/v1/me` nimmt das Token an.

| Angezeigter Fehler | Ursache |
|---|---|
| Gib eine vollständige http://- oder https://-Adresse ein | Die URL ist keine `http(s)`-URL mit Host. |
| Marshal ist unter dieser Adresse nicht erreichbar | Die Verbindung ist gescheitert oder hat zu lange gedauert (5 s Verbindungsaufbau, 10 s insgesamt für die Prüfungen). |
| Marshal unterstützt die API-Version dieser Integration nicht | `/api/versions` listet `1.0` nicht. |
| Marshal hat das API-Token abgelehnt | Marshal hat mit `401` oder `403` geantwortet. |
| Unerwartete Antwort von Marshal; siehe Protokoll | Jede andere Antwort, zum Beispiel eine Antwort, die kein JSON ist. |

Der Titel des Eintrags ist `Marshal (<host>)`. Die URL ist die eindeutige ID des Eintrags: Wer dieselbe Instanz zweimal hinzufügt, bricht mit „Diese Marshal-Instanz ist bereits eingerichtet“ ab.

## Optionen

Die Integration hat eine Option, die du mit **Konfigurieren** an der Integration setzt: die Währung der Kosten.

| Option | Beschreibung |
|---|---|
| Währung | Ein dreistelliger ISO-4217-Code wie `EUR`. Marshal meldet Kosten ohne Währung, deshalb haben die Kostensensoren standardmäßig keine Einheit. Mit Währung sind sie monetäre Sensoren in dieser Währung; die Werte werden nicht umgerechnet. Leer lassen bedeutet keine Einheit. Der Eintrag lädt neu, wenn du die Option änderst. |

Zeitlimits, Werkzeuge, Sprache und Verhalten der Satelliten konfigurierst du in Marshal: [`agent`](../configuration/marshal-yaml/agent.md) und [`satellites.yaml`](../configuration/satellites-yaml.md).

## URL oder Token ändern

Mit **Neu konfigurieren** an der Integration änderst du Adresse oder Token von Marshal, ohne sie zu entfernen. Das Formular fragt nach der Adresse und einem optionalen Token; ein leeres Token behält das aktuelle. Die neuen Werte durchlaufen dieselben Prüfungen wie die Einrichtung. Scheitert eine Prüfung, zeigt das Formular den Fehler und die alte Adresse bleibt in Gebrauch. Die neue Adresse darf nicht zu einem anderen Marshal-Eintrag gehören. Entitäts-IDs und die Assistenten-Pipelines, die den Agenten nutzen, bleiben unverändert.

## Erneute Anmeldung

Home Assistant startet den Schritt zur erneuten Anmeldung, den du unter **Einstellungen > Geräte & Dienste** siehst, wenn Marshal das Token eines Unterhaltungs-Turns (`401` oder `403`), eines AI-Tasks (`401` oder `403`) oder einer Statistik-Anfrage (`401`) ablehnt. Der Agent spricht dazu seinen kurzen Fehler für den Turn.

Der Schritt fragt nur nach dem Token und prüft es gegen `GET /api/v1/me`. Er verlangt den Scope `conversation:write`, und zusätzlich `aitasks:write`, wenn ein abgelehnter AI-Task ihn gestartet hat:

| Angezeigter Fehler | Ursache |
|---|---|
| Marshal hat das API-Token abgelehnt | Marshal hat mit `401` oder `403` geantwortet. |
| Dem API-Token fehlt der Scope `conversation:write` oder `aitasks:write` | Das Token ist gültig, trägt aber den Scope nicht, den der Ablauf verlangt (die Meldung nennt ihn). | |

Fehlende `stats:`-Scopes starten nie eine erneute Anmeldung. Bei Erfolg behält der Eintrag seine URL und lädt mit dem neuen Token neu. Widerrufe danach das alte Token mit `marshal tokens revoke <token-id>`.

## Diagnose

**Diagnose herunterladen** an der Integration liefert eine Datei mit der Marshal-Version, den unterstützten API-Versionen, den Scopes des Tokens und den letzten Statistiken. Token und Adresse von Marshal sind geschwärzt, auch im Titel und in der eindeutigen ID des Eintrags.

## Was die Integration anlegt

Ein Marshal-Gerät mit diesen Entitäten, die nach ihm benannt sind:

- eine Konversationsentität (`conversation.marshal`) für Assist, mit Deutsch und Englisch und gestreamten Antworten;
- eine AI-Task-Entität (`ai_task.marshal`), die Daten für Automationen erzeugt, mit Anhängen. Siehe [AI-Tasks](ai-tasks.md). Sie erzeugt keine Bilder;
- Sensoren, Binärsensoren und ein Zeitplan-Kalender für die Statistiken, die das Token lesen darf. Siehe [Statistiken](stats.md).

## Verwandte Seiten

::: cards
- [Installation](installation.md)
- [Wie es funktioniert](how-it-works.md)
- [Marshals Statistiken in Home Assistant anzeigen](stats.md)
- [AI-Tasks aus Automationen ausführen](ai-tasks.md)
- [Maschinen-Tokens](../guides/authentication/machine-tokens.md)
:::
