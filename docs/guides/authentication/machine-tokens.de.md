---
icon: fa-solid fa-key
description: "Erstelle widerrufbare Tokens mit Scopes für Maschinen-Clients wie die Home-Assistant-Integration, Skripte und Webhook-Absender."
---

# API-Tokens anlegen und verwalten

Erstelle widerrufbare Tokens mit Scopes für Maschinen-Clients wie die Home-Assistant-Integration, Skripte und Webhook-Absender.

## Bevor du anfängst

- Für den Weg über die Weboberfläche: Melde dich mit einer Browser-Sitzung an. Token-Clients können keine Tokens verwalten.
- Für den Weg über die CLI: Shell-Zugriff auf den Marshal-Container.

## Schritte

### Ein Token in der Weboberfläche erstellen

1. Öffne **Einstellungen > Sicherheit**.
2. Wähle unter **API-Tokens**, ein Token zu erstellen. Gib einen Namen (zum Beispiel „Home Assistant“), die Berechtigungen und optional ein Ablaufdatum ein.
3. Kopiere das Token. Marshal zeigt es einmal an und speichert nur seinen Hash.

Das Formular zeigt die Scopes in Gruppen. Jede Gruppe hat ein Kontrollkästchen, das alle ihre Scopes auswählt oder abwählt, und einen gemischten Zustand, wenn nur einige ausgewählt sind. **Home Assistant** wählt alles aus, was die Home-Assistant-Integration nutzt; einzelne Scopes kannst du trotzdem abwählen.

Du kannst nur Scopes vergeben, die du selbst hast. Ein `user` kann kein `admin`-Token erstellen, und das Formular bietet einem `user` die Gruppe `hooks` nicht an.

### Ein Token mit der CLI erstellen

Die CLI funktioniert ohne Web-Anmeldung. Tokens gehören dem Eigentümer der Instanz.

```sh
docker compose exec marshal marshal tokens create --name home-assistant --scope home-assistant
docker compose exec marshal marshal tokens create --name ci --scope tasks:read --scope tasks:write --expires-in-days 90
docker compose exec marshal marshal tokens list
docker compose exec marshal marshal tokens revoke <token-id>
```

`--scope` akzeptiert auch den Namen einer [Scope-Gruppe oder Voreinstellung](#gruppen-und-voreinstellungen). `create` gibt das Token einmal aus, mit den einzelnen Scopes, die es hat, gefolgt von „Store it now; it is not shown again.“ Der Dienstname in deiner Compose-Datei kann abweichen. Siehe die [CLI-Referenz](../../reference/cli.md).

### Das Token nutzen

```http
POST /api/v1/conversation/turns HTTP/1.1
Authorization: Bearer <token>
```

Siehe [API-Authentifizierung](../../api/authentication.md).

### Ein Token widerrufen

Wähle in **Einstellungen > Sicherheit** beim Token **Widerrufen**, oder führe `marshal tokens revoke <token-id>` aus. Die nächste Anfrage mit diesem Token bekommt 401. Widerrufe und Erstellungen werden protokolliert.

## Scopes

| Scope | Erlaubt |
|---|---|
| `conversation:write` | `POST /api/v1/conversation/turns`. Nötig für die Home-Assistant-Integration. |
| `aitasks:write` | `POST /api/v1/ai-tasks`. Nötig für die AI-Task-Entität der Home-Assistant-Integration. |
| `mcp:read` | Den MCP-Server von Marshal unter `/mcp`: Werkzeuge zum Lesen von Gedächtnis, Notizen und Aufgaben. Siehe [MCP-Clients](../integrations/mcp-clients.md). |
| `mcp:write` | Den MCP-Server von Marshal: außerdem `tasks_create` und `ask_marshal`. |
| `tasks:read` | Aufgaben lesen. |
| `tasks:write` | Aufgaben anlegen und ändern. |
| `stats:cost` | Der Abschnitt `cost` von `GET /api/v1/stats`: Kosten heute und in diesem Monat, Anzahl der Läufe und der Median der Zeit bis zur ersten Antwort. |
| `stats:attention` | Der Abschnitt `attention` von `GET /api/v1/stats`: Anzahl offener Freigaben, Eingabeanfragen, Vorschläge und ungelesener Posteingangseinträge. |
| `stats:tasks` | Der Abschnitt `tasks` von `GET /api/v1/stats`: Aufgabenzahlen, Kill-Switch, Zusammenfassung des Zustands und Version. Außerdem das Live-Thema `health`. |
| `stats:schedule` | `GET /api/v1/stats/schedule`: die kommenden Läufe geplanter Aufgaben. |
| `admin` | Admin-Endpunkte und jedes Live-Thema. |
| `hooks:uptime-kuma`, `hooks:proxmox`, `hooks:seerr` | Webhooks dieser Quelle senden. Nur `admin`-Benutzer können sie vergeben. Siehe [Webhooks](../../api/webhooks.md). |

Ein Token mit zu wenigen Scopes bekommt 403. Widerrufene oder abgelaufene Tokens bekommen 401.

Die Stats-Scopes liefern nur Zahlen, Zustände und Zeiten. Sie liefern nie den Text einer Benachrichtigung, einer Freigabe, einer Aufgabe oder einer Warnung zum Zustand. Siehe [Stats](../../api/stats.md).

### Gruppen und Voreinstellungen

Scopes sind in Gruppen geordnet. Ein Gruppenname steht beim Anlegen eines Tokens für alle ihre Scopes.

| Gruppe | Scopes |
|---|---|
| `stats` | `stats:cost`, `stats:attention`, `stats:tasks`, `stats:schedule` |
| `tasks` | `tasks:read`, `tasks:write` |
| `mcp` | `mcp:read`, `mcp:write` |
| `hooks` | `hooks:uptime-kuma`, `hooks:proxmox`, `hooks:seerr` |

`conversation:write`, `aitasks:write` und `admin` gehören zu keiner Gruppe. Die Voreinstellung `home-assistant` wählt `conversation:write`, `aitasks:write` und die Gruppe `stats` aus. Keine Gruppe und keine Voreinstellung enthält `admin`.

Marshal löst eine Gruppe oder Voreinstellung beim Anlegen des Tokens in einzelne Scopes auf, und das Token speichert nur diese. Ein Scope, den eine spätere Version einer Gruppe hinzufügt, erreicht bestehende Tokens nicht. Deine eigenen Scopes begrenzen weiterhin, was du vergeben kannst: Eine Gruppe oder Voreinstellung mit einem Scope, den du nicht hast, wird abgelehnt.

`GET /api/v1/me/tokens/scopes` listet die eigenständigen Scopes, Gruppen und Voreinstellungen, die du vergeben kannst. Es listet nur die Scopes, die du hast, und lässt eine Voreinstellung weg, solange du nicht alle ihre Scopes hast.

## Callback-Tokens des Executors

Tokens der Art `executor_callback` gehören zu Coding-Sitzungen. Sie erscheinen schreibgeschützt in der Liste, lassen sich weder über die API noch über die Oberfläche anlegen und dort nicht widerrufen.

## Prüfen, ob es funktioniert

```sh
curl -sS -H "Authorization: Bearer <token>" https://<marshal-host>/api/v1/me
```

> [!NOTE]
> `/api/v1/me` zeigt die Scopes des Principals. Token-Clients erreichen keine Endpunkte, die Browser-Sitzungen vorbehalten sind, etwa die Verwaltung von Tokens und Secrets.

## Verwandte Seiten

::: cards
- [Assist-Pipeline](../voice/assist-pipeline.md)
- [Webhooks](../../api/webhooks.md)
- [Stats](../../api/stats.md)
- [Secrets](../secrets.md)
:::
