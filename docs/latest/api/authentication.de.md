---
icon: fa-solid fa-key
order: 10
description: "Marshal nimmt zwei Arten von Zugangsdaten an: API-Tokens mit Scopes für Maschinen-Clients und eine Cookie-Sitzung für Personen, die die Weboberfläche nutzen."
---

# Authentifizierung an der API

Marshal nimmt zwei Arten von Zugangsdaten an: API-Tokens mit Scopes für Maschinen-Clients und eine Cookie-Sitzung für Personen, die die Weboberfläche nutzen. Diese Seite beschreibt beide und listet die Scopes der Tokens.

## Maschinen-Tokens

Schick das Token im Header `Authorization`:

```http
Authorization: Bearer <token>
```

Ein Token hat einen Eigentümer, einen Namen, eine Menge von Scopes, einen optionalen Ablaufzeitpunkt und einen Zeitpunkt des Widerrufs. Marshal speichert nur einen Hash des Tokens. Den Klartext zeigt es einmal, beim Anlegen. Ein widerrufenes, abgelaufenes oder unbekanntes Token bekommt `401`.

Ein Token wird nur über seine eigenen Scopes autorisiert. Ein Token mit `tasks:read`, das einen Endpunkt aufruft, der `conversation:write` braucht, bekommt `403`.

### Scopes

| Scope | Erlaubt |
|---|---|
| `conversation:write` | `POST /api/v1/conversation/turns` |
| `tasks:read` | Aufgaben lesen |
| `tasks:write` | Aufgaben ändern |
| `aitasks:write` | `POST /api/v1/ai-tasks` ([AI-Tasks](ai-tasks.md)) |
| `mcp:read` | Marshals MCP-Server unter `/mcp`, lesende Werkzeuge ([MCP-Clients](../guides/integrations/mcp-clients.md)) |
| `mcp:write` | Marshals MCP-Server, zusätzlich `tasks_create` und `ask_marshal` |
| `stats:cost` | `GET /api/v1/stats`, Abschnitt `cost` ([Stats](stats.md)) |
| `stats:attention` | `GET /api/v1/stats`, Abschnitt `attention` |
| `stats:tasks` | `GET /api/v1/stats`, Abschnitt `tasks`; das [Live-Thema](live-events.md) `health` |
| `stats:schedule` | `GET /api/v1/stats/schedule` |
| `admin` | Administrative Endpunkte und jedes [Live-Thema](live-events.md) |
| `hooks:uptime-kuma` | [Webhooks](webhooks.md) von Uptime Kuma senden |
| `hooks:proxmox` | Webhooks von Proxmox VE senden |
| `hooks:seerr` | Webhooks von Seerr senden |

Jedes gültige Token kann `GET /api/v1/me` aufrufen. `GET /api/v1/events` braucht einen Scope pro Thema (siehe [Live-Ereignisse](live-events.md#scopes-der-themen)). Die meisten anderen Endpunkte sind für die Weboberfläche da und brauchen eine Cookie-Sitzung; ein Token erreicht sie nie, egal welche Scopes es hat. Siehe [API-Überblick](index.md#interne-endpunkte-der-spa). Jede Operation in der [API-v1-Referenz](v1/index.md) nennt die Zugangsdaten, die sie annimmt.

Scopes gehören zu Gruppen (`stats`, `tasks`, `mcp`, `hooks`), und die Voreinstellung `home-assistant` wählt aus, was die Home-Assistant-Komponente nutzt. Beim Anlegen eines Tokens löst Marshal einen Gruppen- oder Voreinstellungsnamen in einzelne Scopes auf und speichert nur diese; eine Gruppe, die später wächst, erweitert also nie ein bestehendes Token. Siehe [Maschinen-Tokens](../guides/authentication/machine-tokens.md#gruppen-und-voreinstellungen).

Gib einem Token nur die Scopes, die sein Client braucht. Die Home-Assistant-Komponente braucht `conversation:write` für Assist und `aitasks:write` für ihre AI-Task-Entität. Für die Sensoren und den Kalender braucht sie zusätzlich die `stats:`-Scopes.

### Ein Token anlegen

Auf dem Marshal-Host, im Verzeichnis deiner `docker-compose.yml`:

```sh
docker compose exec marshal marshal tokens create --name home-assistant --scope home-assistant
```

Der Befehl funktioniert ohne Anmeldung im Web, legt das Token für den Eigentümer der Instanz an und gibt den Klartext einmal aus. Wiederhole `--scope` für weitere Scopes oder Gruppennamen und ergänze `--expires-in-days <days>` für ein Token mit Ablauf.

```sh
docker compose exec marshal marshal tokens list
docker compose exec marshal marshal tokens revoke <token-id>
```

Öffne in der Weboberfläche **Sicherheit**, um deine eigenen Tokens zu listen, anzulegen und zu widerrufen. Du kannst nur Scopes vergeben, die du selbst hast; ein Benutzer mit der Rolle `user` kann also kein `admin`- und kein `hooks`-Token anlegen. Jedes Anlegen und jeder Widerruf steht im Audit-Log, mit dir als Akteur.

Tokens der Art `executor_callback` gehören zum Coding-Executor. Sie erscheinen schreibgeschützt in der Liste; du kannst sie weder anlegen noch widerrufen.

Die vollständige Anleitung steht unter [API-Tokens anlegen und verwalten](../guides/authentication/machine-tokens.md).

> [!IMPORTANT]
> Behandle ein Token wie ein Passwort. Bewahre es in einem Secret-Store oder einer Umgebungsvariable des Clients auf, nie in einem Repository, und widerrufe es, wenn der Client außer Dienst geht.

### Ein Token prüfen

```sh
curl -H "Authorization: Bearer <token>" https://marshal.example.com/api/v1/me
```

Oder führe es hier aus, mit **Authorize** und deinem Token (siehe [Die API in der Doku ausprobieren](openapi.md#die-api-in-der-doku-ausprobieren)):

::: request v1 GetMe
:::

```json
{ "id": "…", "displayName": "Lukas", "roles": [], "scopes": ["conversation:write"], "demo": { "enabled": false, "showBadge": true } }
```

`roles` ist bei Token-Principals leer, und `scopes` listet die eigenen Scopes des Tokens.

## Cookie-Sitzungen (Browser)

Die Weboberfläche meldet sich über einen Backend-for-Frontend-Ablauf (BFF) an. Beim Anbieter `oidc` ist Marshal der vertrauliche Client (Authorization Code mit PKCE) und behält die Tokens des Identitätsanbieters auf dem Server. Der Browser bekommt nur ein Sitzungs-Cookie:

- `marshal_session`, `HttpOnly`, `Secure`, `SameSite=Lax`.

Die Anmeldung beginnt bei `/api/v1/auth/login/{provider}` und endet bei `/api/v1/auth/logout`. `GET /api/v1/auth/providers` listet die aktiven Anbieter ohne Authentifizierung. Richte Anbieter unter [OpenID Connect](../guides/authentication/oidc.md) oder [lokale Konten](../guides/authentication/local-accounts.md) ein.

Browser-Sitzungen brauchen HTTPS. Eine Sitzungsanfrage über einfaches HTTP scheitert mit dem Problem-Code `auth.https_required`. Hinter einem TLS-Proxy muss der Proxy `X-Forwarded-Proto` senden, `http.trustForwardedHeaders` muss eingeschaltet bleiben, und ein Proxy auf einem anderen Host oder in einem anderen Container muss in `http.trustedProxies` stehen ([Reverse Proxy](../installation/reverse-proxy.md#dem-proxy-vertrauen)). Header anderer Absender werden ignoriert.

### Anmeldegrenzen und Sperre

Die Endpunkte des `local`-Anbieters für Anmeldung, Einrichtung und Passkey-Registrierung antworten mit `429`, `auth.rate_limited` und dem Header `Retry-After` (Sekunden), wenn eine Client-Adresse mehr als `auth.loginAttemptsPerMinute` Anfragen (Standard 10) in einer Minute an sie sendet.

Fünf falsche Passwörter sperren das Passwort des Kontos eine Zeit lang. Die Sperre gilt nur für die Anmeldung mit Passwort: Passkeys funktionieren weiter, und laufende Sitzungen bleiben bestehen. Ein gesperrtes Konto, ein falsches Passwort und ein unbekannter Benutzername antworten alle mit `401` `auth.invalid_credentials`, demselben Text und brauchen ungefähr gleich lang.

### Passkeys

Passkeys hinzufügen, auflisten und entfernen geht nur in einer angemeldeten Browser-Sitzung. Ein Token bekommt `403`, egal mit welchen Scopes.

| Endpunkt | Zweck |
|---|---|
| `GET /api/v1/auth/local/passkeys` | Die Passkeys des angemeldeten Benutzers: `id`, `name`, `createdAt`. |
| `POST /api/v1/auth/local/passkeys/creation-options` | Optionen, um einen Passkey zu erstellen. |
| `POST /api/v1/auth/local/passkeys` | Speichert den neuen Passkey. |
| `DELETE /api/v1/auth/local/passkeys/{id}` | Entfernt einen. `404` `auth.passkey_not_found`; `409` `auth.last_credential`, wenn er der einzige Weg zur Anmeldung ist (kein Passwort, keine externe Anmeldung, kein weiterer Passkey). |

Eine `returnUrl` muss ein Pfad auf dem Ursprung von Marshal sein. Eine mit Schema, Host, Backslash oder Steuerzeichen wird abgelehnt.

### Neuprüfung der Sitzung

Marshal prüft den Benutzer eines Sitzungs-Cookies höchstens alle 30 Sekunden gegen den Benutzerspeicher: Der Benutzer muss existieren und dieselben Rollen wie die Sitzung haben. Sonst scheitert die Anfrage mit `401`, und das Sitzungs-Cookie wird gelöscht. Ein herabgestufter oder gelöschter Benutzer verliert den Zugriff also innerhalb von 30 Sekunden und meldet sich neu an. Bearer-Tokens sind nicht betroffen.

### Antiforgery

Jede Anfrage, die den Zustand ändert (alles außer `GET`, `HEAD`, `OPTIONS`, `TRACE`) und nicht per Bearer authentifiziert ist, braucht ein Antiforgery-Token im Header `X-XSRF-TOKEN`. Hol dir nach jeder Anmeldung und Abmeldung eines von `GET /api/v1/auth/antiforgery`. Eine fehlgeschlagene Prüfung gibt `400` mit einem dieser Codes zurück:

| Code | Ursache |
|---|---|
| `auth.antiforgery_token_missing` | Der Anfrage fehlt der Header `X-XSRF-TOKEN`. |
| `auth.antiforgery_cookie_insecure` | Der Header ist da, das Antiforgery-Cookie aber nicht, und `Origin` oder `Referer` der Seite ist einfaches `http`. Der Browser hat das `Secure`-Cookie verworfen. |
| `auth.antiforgery_cookie_missing` | Der Header ist da, aber der Browser hat das Antiforgery-Cookie nicht gesendet. |
| `auth.antiforgery_invalid` | Header und Cookie sind da, aber das Token passt nicht zur Sitzung, zum Beispiel nach einer An- oder Abmeldung in einem anderen Tab. |

Bearer-Anfragen überspringen diese Prüfung, weil ein Browser einer Cross-Site-Anfrage kein Bearer-Token anhängen kann. Ausgenommen ist jede Anfrage unter `/api/v1/auth` (Anmeldung, Einrichtung, Passkeys, Abmeldung), die den Zustand ändert: Sie braucht HTTPS und das Token auch mit einem Header `Authorization`, damit ein erfundener Header die Prüfungen nicht abschaltet.

### Rollen und Scopes

Eine Cookie-Sitzung trägt die Scopes ihrer Rollen. Es gelten dieselben Scope-Richtlinien wie für Tokens.

| Rolle | Scopes |
|---|---|
| `user` | `conversation:write`, `tasks:read`, `tasks:write` |
| `admin` | alle Scopes, einschließlich `admin` und der `hooks:*`-Scopes |

Ein Benutzer mit der Rolle `user`, der einen Endpunkt aufruft, der `admin` braucht, bekommt `403`.

## Verwandte Seiten

::: cards
- [API-Tokens anlegen und verwalten](../guides/authentication/machine-tokens.md)
- [Webhooks](webhooks.md)
- [Sicherheitsmodell](../concepts/security-model.md)
:::
