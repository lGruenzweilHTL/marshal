---
icon: fa-solid fa-gauge-high
order: 30
description: "Zeige Kosten, offene Freigaben, Aufgaben, Zustand und Zeitplan von Marshal als Sensoren und Kalender in Home Assistant."
---

# Marshals Statistiken in Home Assistant anzeigen

Zeige Kosten, offene Freigaben, Aufgaben, Zustand und Zeitplan von Marshal als Sensoren und Kalender in Home Assistant und lege sie auf ein Dashboard.

> [!NOTE]
> Die Statistiken brauchen eine Marshal-Version mit den Statistik-Endpunkten und ein Token mit den `stats:`-Scopes. Ohne sie arbeitet die Integration wie bisher: Unterhaltungen und AI-Tasks laufen, und es erscheinen keine Sensoren oder Kalender. Die Statistiken verlangen nie ein neues Token.

## Bevor du anfängst

- Die Integration ist [installiert](installation.md) und funktioniert.
- Marshal bietet `GET /api/v1/stats` an. Ein älteres Marshal antwortet mit `404`, und die Integration legt keine Sensoren an.

## Schritte

::: steps
1. **Token mit dem Preset erstellen**

   Das Preset `home-assistant` wählt alle Scopes aus, die die Integration nutzt:

   ```sh
   docker compose exec marshal marshal tokens create --name home-assistant --scope home-assistant
   ```

   Oder wähle das Preset unter **Sicherheit** in der Marshal-Weboberfläche. Kopiere das Token. Siehe [Maschinen-Tokens](../guides/authentication/machine-tokens.md).

2. **Token in Home Assistant eintragen**

   Öffne **Einstellungen > Geräte & Dienste > Marshal**, wähle **⋮ > Neu konfigurieren**, lass die Adresse stehen und trage das Token ein.

3. **Optional: Währung wählen**

   Wähle **Konfigurieren** und gib einen Währungscode wie `EUR` ein. Siehe [Optionen](configuration.md#optionen).
:::

Die Entitäten folgen den Scopes des Tokens. Lässt du bei einem neuen Token einen Scope weg, verschwinden die zugehörigen Entitäten nach der nächsten Neukonfiguration. Ein kurzer Ausfall von Marshal entfernt nie Entitäten; sie werden nicht verfügbar und erholen sich von selbst.

## Entitäten

Jede Entität gehört zum Marshal-Gerät. Home Assistant liest Marshal etwa einmal pro Minute, mit einer Anfrage für alle Sensoren.

| Entität | Einheit | Scope | Bedeutung |
|---|---|---|---|
| `sensor.marshal_cost_today` | keine oder deine Währung | `stats:cost` | Kosten von heute in deiner Zeitzone. |
| `sensor.marshal_cost_this_month` | keine oder deine Währung | `stats:cost` | Kosten des laufenden Monats. |
| `sensor.marshal_runs_today` | keine | `stats:cost` | Durchläufe heute. |
| `sensor.marshal_failed_runs_today` | keine | `stats:cost` | Fehlgeschlagene Durchläufe heute. |
| `sensor.marshal_median_time_to_first_reply` | ms | `stats:cost` | Mediane Zeit bis zur ersten Antwort der letzten 24 Stunden. Unbekannt ohne Durchläufe. |
| `sensor.marshal_open_approvals` | keine | `stats:attention` | Offene Freigaben. Nur die Zahl; gib in Marshal frei. |
| `sensor.marshal_pending_input_requests` | keine | `stats:attention` | Offene Rückfragen. |
| `sensor.marshal_open_suggestions` | keine | `stats:attention` | Offene Vorschläge. |
| `sensor.marshal_unread_inbox_items` | keine | `stats:attention` | Ungelesene Einträge im Posteingang. |
| `sensor.marshal_running_tasks` | keine | `stats:tasks` | Laufende Aufgaben. |
| `sensor.marshal_waiting_tasks` | keine | `stats:tasks` | Wartende Aufgaben. |
| `sensor.marshal_failed_tasks_last_day` | keine | `stats:tasks` | Aufgaben, die in den letzten 24 Stunden fehlgeschlagen sind. |
| `sensor.marshal_next_scheduled_run` | Zeitstempel | `stats:tasks` | Nächster geplanter Lauf. Unbekannt, wenn keiner geplant ist. |
| `sensor.marshal_health_warnings` | keine | `stats:tasks` | Anzahl der Gesundheitswarnungen. |
| `sensor.marshal_version` | keine | `stats:tasks` | Marshal-Version (Diagnose-Entität). |
| `binary_sensor.marshal_kill_switch` | keine | `stats:tasks` | An, solange der Not-Aus aktiv ist. |
| `binary_sensor.marshal_health_problem` | keine | `stats:tasks` | An, wenn es eine Gesundheitswarnung gibt. Das Attribut `severity` ist `warning` oder `error`. |
| `calendar.marshal_schedule` | keine | `stats:schedule` | Läufe geplanter Aufgaben. Nur lesbar. |

Die Zahlen und Statistiken enthalten keinen Text von Freigaben, Benachrichtigungen, Aufgaben oder Warnungen. Der Kalender zeigt Namen von Aufgaben, nie ihre Ziele; eine Aufgabe ohne Namen heißt „Geplante Aufgabe“. Jeder Lauf ist ein Termin von 15 Minuten, weil Marshal keine Dauern vorhersagt.

Marshal meldet Kosten ohne Währung, deshalb haben die Kostensensoren keine Einheit, bis du eine festlegst. Die Währung ist nur eine Beschriftung: Marshals Werte werden nicht umgerechnet. Die Zähler für heute und den Monat melden, wann ihr Zeitraum begann, damit die Langzeitstatistik den Neustart richtig behandelt.

## Dashboard

Füge diese Ansicht einem Dashboard hinzu: **Dashboard bearbeiten > ⋮ > Raw-Konfigurationseditor**, dann unter `views:` einfügen. Sie nutzt nur eingebaute Karten. Entferne die Karten von Entitäten, die dein Token nicht hat.

```yaml
title: Marshal
path: marshal
type: sections
max_columns: 3
sections:
  - type: grid
    cards:
      - type: heading
        heading: Offene Punkte
        icon: mdi:bell-alert-outline
      - type: tile
        entity: sensor.marshal_open_approvals
        name: Freigaben
      - type: tile
        entity: sensor.marshal_pending_input_requests
        name: Rückfragen
      - type: tile
        entity: sensor.marshal_open_suggestions
        name: Vorschläge
      - type: tile
        entity: sensor.marshal_unread_inbox_items
        name: Eingang
  - type: grid
    cards:
      - type: heading
        heading: Aufgaben und Zustand
        icon: mdi:list-status
      - type: tile
        entity: sensor.marshal_running_tasks
        name: Laufend
      - type: tile
        entity: sensor.marshal_waiting_tasks
        name: Wartend
      - type: tile
        entity: sensor.marshal_failed_tasks_last_day
        name: Fehler (24 h)
      - type: tile
        entity: sensor.marshal_next_scheduled_run
        name: Nächster Lauf
      - type: tile
        entity: binary_sensor.marshal_health_problem
        name: Zustand
      - type: tile
        entity: binary_sensor.marshal_kill_switch
        name: Not-Aus
  - type: grid
    cards:
      - type: heading
        heading: Kosten und Nutzung
        icon: mdi:cash-multiple
      - type: tile
        entity: sensor.marshal_cost_today
        name: Kosten heute
      - type: tile
        entity: sensor.marshal_cost_this_month
        name: Kosten im Monat
      - type: tile
        entity: sensor.marshal_runs_today
        name: Läufe heute
      - type: tile
        entity: sensor.marshal_failed_runs_today
        name: Fehlgeschlagen
      - type: tile
        entity: sensor.marshal_median_time_to_first_reply
        name: Erste Antwort
      - type: history-graph
        hours_to_show: 72
        entities:
          - sensor.marshal_cost_today
  - type: grid
    cards:
      - type: heading
        heading: Zeitplan
        icon: mdi:calendar-clock
      - type: calendar
        initial_view: listWeek
        entities:
          - calendar.marshal_schedule
```

## Verwandte Seiten

::: cards
- [Die Home-Assistant-Komponente konfigurieren](configuration.md)
- [Maschinen-Tokens](../guides/authentication/machine-tokens.md)
- [Fehlerbehebung der Home-Assistant-Komponente](troubleshooting.md)
:::
