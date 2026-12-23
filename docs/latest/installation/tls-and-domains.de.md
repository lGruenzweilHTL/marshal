---
icon: fa-solid fa-lock
order: 50
description: "Wähle Hostname und Zertifikat so, dass Browser, Passkeys und Push-Links funktionieren."
---

# TLS und Domains

Wähle Hostname und Zertifikat so, dass Browser, Passkeys und Push-Links funktionieren.

## Warum das wichtig ist

- Browser-Sitzungen brauchen HTTPS ([Reverse Proxy](reverse-proxy.md)).
- Passkeys sind an eine Domain gebunden. Standardmäßig nutzt Marshal den Host der Anfrage. Setz `serverDomain` am Provider `local`, wenn der Proxy den Host-Header nicht prüft:

```yaml
auth:
  providers:
    - name: local
      type: local
      serverDomain: marshal.example.com
```

- Ein OIDC-Provider braucht die Redirect-URI `https://<host>/signin-oidc/<provider name>`. Nimm ein Pfadpräfix mit auf.
- Links in Push-Benachrichtigungen nutzen `notifications.publicUrl`. Displays laden Medien von `displays.mediaBaseUrl`, das ein Fernseher erreichen muss; reines HTTP im LAN ist für sie oft am besten.
- Ein Wechsel der Domain macht bestehende Passkeys ungültig.

Der Installer fragt, welchen Weg du willst ([die drei Wege](installer-questions.md#5-wie-du-marshal-öffnest)). Was das Zertifikat schützt und was nicht: [Sicherheitshinweise](../concepts/security-model.md#der-installer-und-die-erste-anmeldung).

## Möglichkeiten

| Aufbau | Zertifikat |
|---|---|
| Öffentliche Domain | Let's Encrypt in Caddy oder Traefik (HTTP- oder DNS-Challenge) |
| Heim-Domain ohne öffentlichen Zugang | DNS-Challenge bei deinem DNS-Anbieter oder ein Wildcard-Zertifikat |
| Nur LAN | [Marshals eigenes Zertifikat](#marshals-eigenes-zertifikat) oder eigene CA des Proxys (Caddy `tls internal`); importiere das Wurzelzertifikat auf deine Geräte |
| VPN-Overlay | Die eigene HTTPS-Funktion des Overlays |

Home Assistant ruft Marshal mit einem API-Token auf und kann deshalb im LAN reines HTTP oder HTTPS nutzen. Mit einer privaten CA muss Home Assistant der Wurzel vertrauen.

Steht ein Proxy davor, muss Marshal der Adresse des Proxys vertrauen, sonst zählt der Browser weiter als reines HTTP (`auth.https_required`). In Docker ist das meist das Gateway oder das Subnetz des Compose-Netzes, nicht `127.0.0.1`: siehe [Dem Proxy vertrauen](reverse-proxy.md#dem-proxy-vertrauen).

## Marshals eigenes Zertifikat

Für ein LAN ohne Domain und ohne Reverse Proxy kann Marshal selbst HTTPS liefern. Es erstellt das Zertifikat, legt es in `/data/tls` ab und erneuert es.

```yaml
http:
  localCertificate:
    enabled: true
    names: [marshal.lan, 10.0.0.35]   # jeder Name und jede Adresse, die Browser benutzen
```

Veröffentliche den Port neben 8080 (`ports: ["8080:8080", "8443:8443"]`) und starte neu. Marshal antwortet dann auf `https://10.0.0.35:8443/`; einfaches HTTP auf 8080 bleibt für Home Assistant und andere Clients mit Token ([Schlüssel](../configuration/marshal-yaml/http.md)).

- **Zertifikatswarnung.** Browser kennen den Root noch nicht und warnen einmal je Gerät. Gib den Root mit `docker compose exec marshal marshal tls export > marshal-root.pem` aus und installiere ihn auf jedem Gerät als vertrauenswürdiges Zertifikat ([`marshal tls export`](../reference/cli.md#marshal-tls-export)). Danach ist die Warnung weg.
- **Was der Root darf.** Er trägt eine Namensbeschränkung für genau die konfigurierten Namen und Adressen, ein gestohlener Schlüssel aus `/data/tls` kann also für keine andere Seite bürgen. Ein DNS-Name erlaubt auch seine Subdomains. Halte `/data/tls` und die [Backups](../guides/backups-and-restore.md) trotzdem privat.
- **Erneuerung.** Das Serverzertifikat gilt 397 Tage und wird 30 Tage vor dem Ende ohne Neustart ersetzt. Der Root gilt 10 Jahre.
- **Geänderte Adresse.** Trag die neue Adresse in `names` ein und starte neu. Erlaubt der alte Root sie nicht, erstellt Marshal einen neuen Root und loggt es; installiere den neuen Root auf deinen Geräten. Eine feste Adresse vermeidet das.
- **Passkeys** funktionieren nicht auf einer IP-Adresse. Öffne Marshal über einen Namen (`marshal.lan`), um sie zu nutzen; die Weboberfläche blendet sie auf IP-Adressen aus.
- **Home Assistant** kann keinen privaten Root nutzen: verbinde es mit `http://<Host>:8080`.

## Prüfen, ob es funktioniert

Öffne `https://<host>/` ohne Zertifikatswarnung, melde dich an und füge unter **Sicherheit** einen Passkey hinzu.

## Verwandte Seiten

::: cards
- [`auth`](../configuration/marshal-yaml/auth.md)
- [Lokale Konten](../guides/authentication/local-accounts.md)
:::
