---
icon: fa-solid fa-fingerprint
description: "Übernimm beim ersten Start den Eigentümer der Instanz und melde dich dann mit einem Passkey oder einem Passwort an."
---

# Mit einem lokalen Konto anmelden

Übernimm beim ersten Start den Eigentümer der Instanz und melde dich dann mit einem Passkey oder einem Passwort an.

## Bevor du anfängst

- Marshal ist über HTTPS erreichbar. Browser-Sitzungen und das Antiforgery-Token brauchen HTTPS; über reines HTTP scheitert die Einrichtung mit dem Problem `auth.https_required`.
- `auth.providers` in `marshal.yaml` hat einen Provider `local`:

```yaml [/config/marshal.yaml]
auth:
  providers:
    - name: local
      type: local
```

Es ist nur ein Provider `local` erlaubt. Provider-Namen bestehen aus Kleinbuchstaben, Ziffern und `-`. Änderungen an `auth` brauchen einen Neustart.

## Schritte

::: steps
1. **Führe die Ersteinrichtung aus**

   Solange der Eigentümer der Instanz nicht übernommen ist, könnte ihn jeder übernehmen, der Marshal erreicht. Die Einrichtung braucht deshalb einen einmaligen Einrichtungscode. Der Installer gibt ihn aus, dazu einen Link, der ihn enthält. Um später einen Code zu bekommen, oder einen neuen, führe aus:

   ```sh
   docker compose exec marshal marshal setup-code
   ```

   Ein neuer Aufruf ersetzt den alten Code. Marshal speichert nur einen Hash des Codes und schreibt ihn nie ins Log.

   Öffne Marshal im Browser. Solange der Eigentümer der Instanz nicht übernommen ist, erscheint die Einrichtungsseite.

   1. Gib den Einrichtungscode ein. Der Link vom Installer füllt ihn aus.
   2. Gib einen Benutzernamen, optional einen Anzeigenamen und ein Passwort mit mindestens 12 Zeichen ein.
   3. Schick das Formular ab.

   Die Einrichtung löscht den Code, setzt die Zugangsdaten des Eigentümers, gibt ihm die Rolle `admin`, behält seine ID und meldet dich an. Danach ist die Einrichtung nicht mehr erreichbar, und ihr Endpunkt antwortet mit 404.

2. **Füg einen Passkey hinzu**

   1. Öffne **Einstellungen > Sicherheit**.
   2. Gib dem Passkey unter **Passkeys** optional einen Namen (zum Beispiel „Handy“) und wähle **Passkey hinzufügen**.
   3. Bestätige mit Fingerabdruck, Gesicht oder Geräte-PIN.

   Ab dann kannst du dich mit dem Passkey statt mit dem Passwort anmelden. Das Passwort bleibt als Rückfall.
:::

## Prüfen, ob es funktioniert

Melde dich ab und wieder an, zuerst mit dem Passkey, dann mit dem Passwort.

## Sitzungen und Sperre

- Das Sitzungs-Cookie heißt `marshal_session`: HttpOnly, Secure, `SameSite=Lax`. Es gilt 14 Tage und verlängert sich bei Nutzung.
- Fünf fehlgeschlagene Passwortversuche sperren die Anmeldung mit Passwort eine Zeit lang. Solange sie gesperrt ist, bekommt auch das richtige Passwort dieselbe Antwort `401` wie ein falsches. Die Anmeldung mit Passkey und laufende Sitzungen sind nicht betroffen.
- Jede Anfrage unter `/api/v1/auth`, die den Zustand ändert, braucht HTTPS und ein Antiforgery-Token, auch wenn sie einen Header `Authorization` trägt.
- Die Anmelde-Endpunkte nehmen von einer Client-Adresse `auth.loginAttemptsPerMinute` Anfragen pro Minute an (Standard 10). Weitere bekommen `429` mit `auth.rate_limited`.
- Eine laufende Sitzung endet innerhalb von 30 Sekunden, wenn ihr Benutzer gelöscht wird oder andere Rollen bekommt. Der Benutzer meldet sich neu an.
- Unter **Einstellungen > Sicherheit** kannst du deine Passkeys ansehen und entfernen. Den einzigen Weg zur Anmeldung zu entfernen wird abgelehnt. API-Tokens können Passkeys nicht verwalten.
- Passkeys sind an den Hostnamen gebunden. Prüft dein Reverse Proxy den Host-Header nicht, setz `serverDomain` (zum Beispiel `marshal.example.com`) am Provider `local`.

## Weitere Benutzer

Der Provider `local` deckt den Eigentümer der Instanz ab. Marshal ist für mehrere Benutzer vorbereitet, aber weitere Personen melden sich über [OIDC](oidc.md) an. Ein Benutzer kann sowohl eine OIDC-Anmeldung als auch lokale Zugangsdaten haben; so hast du einen Notfallzugang, wenn der Identity Provider ausfällt.

## Fehlerbehebung

- „Marshal must be opened over HTTPS“: Nimm die HTTPS-Adresse ([Reverse Proxy](../../installation/reverse-proxy.md)).
- Die Einrichtungsseite fehlt: Der Eigentümer ist schon übernommen (Passwort, Passkey oder externe Anmeldung).
- `auth.setup_code_required` oder `auth.setup_code_invalid`: Führe `marshal setup-code` im Container aus und gib den neuen Code ein. Falsche Codes zählen für die Anmeldegrenze weiter unten.
- Kein Passkey-Knopf bei einer Adresse wie `https://10.0.0.35:8443`: Ein Passkey lässt sich nicht an eine IP-Adresse binden. Nutze das Passwort oder öffne Marshal unter einem Hostnamen.
- Der Passkey scheitert auf einer neuen Domain: Passkeys sind an den Hostnamen gebunden; füge einen neuen hinzu.

## Verwandte Seiten

::: cards
- [Referenz von `auth`](../../configuration/marshal-yaml/auth.md)
- [Maschinen-Tokens](machine-tokens.md)
- [Sicherheitsmodell](../../concepts/security-model.md)
:::
