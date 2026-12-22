---
icon: fa-solid fa-gauge-high
order: 50
description: "GET /api/v1/stats und /api/v1/stats/schedule liefern Zahlen, Zustände und kommende Läufe für Dashboards, begrenzt durch Scopes und ohne Inhalte."
---

# Stats

`GET /api/v1/stats` liefert Zahlen und Zustände für Dashboards. `GET /api/v1/stats/schedule` listet die kommenden Läufe geplanter Aufgaben. Beide liefern nur Zahlen, Zustände, Zeiten und Namen, nie den Text einer Benachrichtigung, einer Freigabe, eines Vorschlags, eines Aufgabenziels oder einer Warnung zum Zustand.

## Autorisierung

Jeder Abschnitt von `/stats` braucht seinen eigenen [Scope](authentication.md#scopes). Eine Browser-Sitzung hat die Scopes ihrer Rolle, daher entscheiden für Sitzungen und Tokens dieselben Scopes.

| Scope | Erlaubt |
|---|---|
| `stats:cost` | Den Abschnitt `cost` |
| `stats:attention` | Den Abschnitt `attention` |
| `stats:tasks` | Den Abschnitt `tasks` |
| `stats:schedule` | `GET /api/v1/stats/schedule` |

Ein Aufrufer ohne einen der drei Abschnitts-Scopes bekommt `403`. Ein Abschnitt, den die Scopes des Aufrufers nicht erlauben, fehlt in der Antwort; er ist nicht `null`. Die [Scope-Gruppe](../guides/authentication/machine-tokens.md#gruppen-und-voreinstellungen) `stats` wählt alle vier Scopes aus.

## `GET /api/v1/stats`

```json
{
  "cost": { "today": 0.42, "month": 7.1, "runsToday": 12, "failedRunsToday": 1, "medianFirstReplyMs": 820 },
  "attention": { "approvals": 1, "inputRequests": 0, "suggestions": 2, "inbox": 3 },
  "tasks": {
    "running": 1, "waiting": 0, "failedLastDay": 0, "nextRunAt": "2026-06-02T05:00:00+00:00",
    "killSwitchActive": false, "healthWarnings": 1, "healthSeverity": "warning", "version": "1.2.3"
  }
}
```

| Abschnitt | Feld | Beschreibung |
|---|---|---|
| `cost` | `today`, `month` | Kosten von heute und vom laufenden Monat bisher, in der eingestellten Preiseinheit und ohne Währung. Tag und Monat folgen der Zeitzone des Benutzers. |
| `cost` | `runsToday`, `failedRunsToday` | Läufe, die heute gestartet sind, und davon die mit Fehler beendeten. |
| `cost` | `medianFirstReplyMs` | Median der Zeit bis zur ersten Antwort der letzten 24 Stunden. `null`, wenn kein Lauf eine Zeit erfasst hat. |
| `attention` | `approvals`, `inputRequests` | Offene Freigaben und wartende Eingabeanfragen. |
| `attention` | `suggestions`, `inbox` | Offene Vorschläge und ungelesene Posteingangseinträge. |
| `tasks` | `running`, `waiting`, `failedLastDay` | Agent-Aufgaben nach Zustand. Systemjobs zählen nicht mit. |
| `tasks` | `nextRunAt` | Der nächste geplante Lauf einer Agent-Aufgabe. `null`, wenn keiner geplant ist. |
| `tasks` | `killSwitchActive` | Ob der Kill-Switch aktiv ist. |
| `tasks` | `healthWarnings`, `healthSeverity` | Anzahl der aktuellen Warnungen zum Zustand und der höchste Schweregrad (`warning` oder `error`). `null` ohne Warnungen. |
| `tasks` | `version` | Die Version von Marshal. |

## Zeitplan

```http
GET /api/v1/stats/schedule?from=2026-06-02T00:00:00Z&to=2026-06-09T00:00:00Z
```

```json
{ "runs": [{ "taskId": "…", "name": "Briefing", "startsAt": "2026-06-02T05:00:00+00:00" }], "truncated": false }
```

Die Antwort listet die Läufe der unfertigen geplanten Agent-Aufgaben des Eigentümers (Trigger `cron` und `at`) von `from` (einschließlich) bis `to` (ausschließlich), nach Zeit sortiert. Marshal löst wiederkehrende Aufgaben in der Zeitzone des Benutzers auf, auch über eine Zeitumstellung hinweg. Ereignisgesteuerte Aufgaben, Systemjobs und Läufe in der Vergangenheit stehen nicht in der Liste. `name` ist `null` bei einer Aufgabe ohne Namen. Das Ziel wird nie zurückgegeben.

| Grenze | Wert |
|---|---|
| Zeitraum | Höchstens 62 Tage. Ein fehlender, leerer, umgekehrter oder längerer Zeitraum gibt `400` zurück. |
| Läufe | Höchstens 500. `truncated` ist `true`, wenn nach dem letzten gelisteten Lauf noch weitere folgten. |

## Verwandte Seiten

::: cards
- [Authentifizierung](authentication.md)
- [Live-Ereignisse](live-events.md)
- [Maschinen-Tokens](../guides/authentication/machine-tokens.md)
:::
