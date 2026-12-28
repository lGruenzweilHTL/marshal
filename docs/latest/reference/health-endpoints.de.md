---
icon: fa-solid fa-heart-pulse
description: "Die unversionierten Endpunkte von Marshal und vom Executor-Host, die den Zustand und die unterstützten Versionen melden."
---

# Endpunkte für Zustand und Erkennung

Die unversionierten Endpunkte von Marshal und vom Executor-Host, die den Zustand und die unterstützten Versionen melden.

## Marshal

### `GET /health`

Liveness und Readiness. Keine Authentifizierung. Die Antwort enthält nur den Gesamtstatus, keine Namen der Prüfungen, Beschreibungen oder Warnungen, und verrät so nichts über deine Konfiguration. Nutze den Endpunkt für Healthchecks von Containern und für Uptime-Monitore. Für Details liest du als angemeldeter Benutzer die Warnungen von [`GET /api/v1/system/health`](#get-apiv1systemhealth).

```sh
curl -s http://<marshal>:8080/health
```

| HTTP-Status | Body | Bedeutung |
|---|---|---|
| `200` | `{"status":"healthy"}` | Alle Prüfungen sind gesund. |
| `200` | `{"status":"degraded"}` | Mindestens eine Prüfung hat Warnungen. Marshal bedient weiter Anfragen. |
| `503` | `{"status":"unhealthy"}` | Mindestens eine Prüfung ist gescheitert. |

Die HTTP-Statuscodes sind dieselben wie in früheren Versionen, Healthchecks, die nur den Status auswerten, funktionieren also weiter. Frühere Versionen lieferten zusätzlich ein Objekt `checks`; es entfällt. Monitore, die es ausgewertet haben, lesen stattdessen `/api/v1/system/health`.

### Prüfungen

Marshal führt diese Prüfungen aus und fasst sie im Gesamtstatus zusammen. Ihre Befunde erscheinen als Warnungen (mit `component`, Code und Meldung) in `GET /api/v1/system/health`.

| Prüfung | Gesund | Eingeschränkt oder ungesund |
|---|---|---|
| `database` | Die Datenbank antwortet. | `unhealthy`: nicht erreichbar. |
| `config` | Die Konfigurationsdateien sind geladen. | `degraded`: Eine Datei ist beim Neuladen gescheitert (die vorherige Version bleibt aktiv), oder ein Skill oder Template wurde abgelehnt. |
| `secrets` | Jedes referenzierte Secret ist auflösbar. | `degraded`: Eine optionale Secret-Referenz ist nicht auflösbar (die Warnung nennt die Referenz, nie einen Wert). Ein Secret, das der Start braucht (API-Schlüssel der Modelle, OIDC-Client-Secret, das Home-Assistant-Token), lässt stattdessen den Start scheitern. |
| `mcp` | Jeder MCP-Server ist verbunden. | `degraded`: Ein Server ist ausgefallen oder verbindet sich gerade, ein `untrustedTools`-Glob trifft kein Werkzeug, oder eine Datei in `/config/mcp` wurde abgelehnt. Die Werkzeuge eines ausgefallenen Servers sind verborgen; andere Werkzeuge funktionieren weiter. |
| `memory` | Die Erweiterung `sqlite-vec` lädt. | `unhealthy`: Sie lädt nicht. Die Vektorsuche scheitert, bis sie lädt. |
| `tools` | Jeder Name in `tools.core` ist bekannt. | `degraded`: `tools.core` nennt einen unbekannten Namensraum. |
| `homeassistant` | Nicht konfiguriert oder verbunden. | `degraded`: `ha.url` ist gesetzt und es gibt keine Verbindung. |

> [!NOTE]
> Die Weboberfläche zeigt die Warnungen auf der Seite **System** und schiebt das Zustands-Widget auf **Start** nach oben, wenn der Status nicht gesund ist. Kann sie die Warnungen nicht lesen, zeigt sie nur den Gesamtstatus.

### `GET /api/versions`

Listet die API-Versionen, die dieser Build bedient. Keine Authentifizierung. Die Home-Assistant-Komponente ruft den Endpunkt bei der Einrichtung auf.

```json
{ "supported": ["1.0"], "deprecated": [] }
```

Eine Anfrage an eine unbekannte `/api/...`-Route oder eine nicht unterstützte Version gibt `404` mit dem Problem-Code `api.unsupported_version`, dem Header `api-supported-versions` und der Liste `supportedVersions` zurück.

### `GET /api/v1/system`

Braucht Authentifizierung. Gibt die Version der Anwendung (`version`), `supportedApiVersions`, `deprecatedApiVersions`, `eventSources` und `simulatedIntegrations` zurück. `eventSources` nennt für jede Ereignisquelle ihren Namen `source`, den Verbindungsstatus `connected`, ob sie eine Webhook-Quelle ist (`webhook`), und `lastReceivedAt`. Bei Webhook-Quellen bedeutet `connected`, dass in den letzten 24 Stunden ein Webhook angekommen ist. Siehe [Ereignisse](events.md). `simulatedIntegrations` nennt die Integrationen, die der [Demo-Modus](../guides/demo-mode.md) simuliert (`home_assistant`, `printers`, `mail`, `rss`, `notes`, `web`); ohne Demo-Modus ist die Liste leer.

### `GET /api/v1/system/health`

Braucht einen angemeldeten Benutzer oder ein Token mit dem Scope `admin`. Gibt `warnings` zurück: die aktuellen Warnungen zum Zustand, zuerst Fehler, dann nach Komponente und Code. Ist alles in Ordnung, ist die Liste leer. Änderungen erscheinen auf dem Live-Thema `health` (Ereignis `health.changed`, siehe [Live-Ereignisse](../api/live-events.md)). Das anonyme `/health` liefert nur den Gesamtstatus.

#### Warnungen zum Zustand

Jede Warnung hat eine Komponente `component` (zum Beispiel `database`, `mcp:paperless`), einen stabilen `code`, eine `severity` (`warning` oder `error`), eine `message` auf Deutsch und Englisch, einen optionalen `link` in die Weboberfläche und `since`, den Zeitpunkt ihres ersten Auftretens. Marshal schreibt die Meldungen selbst; sie enthalten nie Secret-Werte oder Text aus externen Systemen. Details zu Fehlern bleiben im Log und in der Konfigurationsansicht.

| Code | Schwere | Bedeutung |
|---|---|---|
| `database.unreachable` | error | Die Datenbank antwortet nicht. |
| `memory.vector_search_unavailable` | error | Die Vektorsuche im Gedächtnis ist nicht verfügbar. |
| `secrets.missing` | warning | Ein Secret, auf das `/config` verweist, lässt sich nicht auflösen. |
| `config.reload_failed` | warning | Das Neuladen einer Datei in `/config` ist gescheitert; die vorherige Version bleibt aktiv. |
| `config.skill_rejected` | warning | Ein Skill wurde abgelehnt. |
| `config.template_rejected` | warning | Ein Template wurde abgelehnt. |
| `homeassistant.disconnected` | warning | Der Websocket zu Home Assistant ist getrennt. |
| `mcp.unreachable` | warning | Ein MCP-Server ist ausgefallen; seine Werkzeuge sind verborgen. |
| `mcp.config_rejected` | warning | Eine Datei eines MCP-Servers wurde abgelehnt. |
| `mcp.untrusted_tools_unmatched` | warning | Ein `untrustedTools`-Glob passt auf kein Werkzeug des Servers. |
| `mcp.tool_pending` | warning | Ein Werkzeug eines MCP-Servers wartet auf Freigabe ([Werkzeug-Pinning](../configuration/mcp-servers.md#werkzeug-pinning)). |
| `plugin.pending` | warning | Ein Plugin ist neu oder geändert und wartet auf [Freigabe](../guides/integrations/plugins.md#ein-plugin-freigeben). |
| `plugin.invalid` | warning | Ein Plugin hat Fehler und ist inaktiv. |
| `plugin.tools_rejected` | warning | Die Werkzeuge eines aktiven Plugins fehlen, weil eine andere Quelle den Namen schon verwendet, zum Beispiel ein MCP-Server mit derselben Id. |
| `model.unreachable` | warning | Der Anbieter eines konfigurierten Modells oder des Embedding-Modells antwortet nicht. Die Komponente ist `model:<key>` (`model:embedding` beim Embedding-Modell). |
| `model.unauthorized` | warning | Der Anbieter lehnt den API-Schlüssel eines Modells ab. |
| `model.missing` | warning | Der Anbieter antwortet, hat das Modell aber nicht. Bei Ollama nennt die Meldung den Befehl `ollama pull`. |
| `tools.unknown_core_namespace` | warning | `tools.core` nennt einen Namensraum, den keine Werkzeugquelle hat. |
| `http.forwarded_headers_unconfigured` | warning | `http.trustForwardedHeaders` ist eingeschaltet und eine Anfrage trug `X-Forwarded-*`-Header von einer nicht vertrauenswürdigen Adresse, sodass sie ignoriert wurden. Die Meldung nennt jede solche Adresse (höchstens 8, nie die Header-Werte), auch wenn `http.trustedProxies` oder ein `serverDomain` gesetzt ist, denn dann ist der Eintrag falsch. Das Log hat eine Zeile je neuer Adresse. Dieselbe Adresse in `http.trustedProxies` behebt es ([Reverse Proxy](../installation/reverse-proxy.md#dem-proxy-vertrauen)). |
| `ha.mcp_not_exposed_only` | warning | Dein Home Assistant bietet die MCP-Adresse nur für freigegebene Entitäten (`/api/mcp/assist`) nicht an. Marshal nutzt die Hauptadresse und fragt bei Aufrufen ohne erkennbares Ziel nach. Aktualisiere Home Assistant ([MCP-Server von Home Assistant](../guides/integrations/home-assistant-mcp.md#was-das-modell-erreichen-kann)). |

Die `model.*`-Warnungen kommen aus einer Listenabfrage an jeden Modellanbieter etwa alle fünf Minuten: Ollamas Modellliste, `/models` eines OpenAI-kompatiblen Servers und bei Claude eine Modellabfrage. Das sind reine Metadaten-Abfragen: Es gibt weder einen Completion- noch einen Embedding-Aufruf, und nichts wird berechnet. Eine Warnung verschwindet von selbst etwa fünf Minuten, nachdem der Anbieter wieder funktioniert. Ein OpenAI-kompatibler Server ohne Modellliste löst kein `model.missing` aus. [`marshal check`](cli.md#marshal-check) macht stattdessen einen echten Aufruf.

Die Weboberfläche zeigt die Warnungen in einem Banner auf jeder Seite, und das Modell kann sie mit `system.health` lesen (siehe [Werkzeuge](tools.md)). Du kannst das Banner schließen; es erscheint wieder, sobald sich die Warnungen ändern, auch wenn eine behobene Warnung erneut auftritt. Auf Smartphones ist es eine Zeile hoch.

### Andere unversionierte Pfade

`/openapi/{document}.json`, die Callbacks der Authentifizierung und die Routen der Weboberfläche sind ebenfalls unversioniert. Siehe [OpenAPI](../api/openapi.md).

## Executor-Host

Der eigene [Executor-Host](../installation/executor-host.md) beantwortet `GET /health` ohne Authentifizierung.

```json
{ "status": "ok" }
```

## Verwandte Seiten

::: cards
- [Beobachtbarkeit](../guides/observability.md)
- [Metriken und Traces](metrics-and-traces.md)
- [API-Überblick](../api/index.md)
- [Fehlerbehebung](../guides/troubleshooting.md)
:::
