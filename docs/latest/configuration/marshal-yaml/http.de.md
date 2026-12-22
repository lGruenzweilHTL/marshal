---
icon: fa-solid fa-globe
description: "Adresse zum Lauschen, Basispfad hinter dem Reverse Proxy und Umgang mit Forwarded-Headern."
---

# `http`

Adresse zum Lauschen, Basispfad hinter dem Reverse Proxy und Umgang mit Forwarded-Headern.

## Beispiel

```yaml
http:
  pathBase: /marshal
  trustForwardedHeaders: true
  trustedProxies:
    - 172.18.0.0/16
  localCertificate:
    enabled: true
    names: [marshal.lan, 10.0.0.35]
```

## Schlüssel

| Schlüssel | Typ | Standard | Beschreibung |
|---|---|---|---|
| `http.pathBase` | Zeichenkette | nicht gesetzt (leer) | Präfix jeder Route hinter einem Reverse Proxy, zum Beispiel `/marshal`. Es steht auch vor der versionierten API: `/marshal/api/v1/conversation/turns`. Die API-Version selbst ist nie konfigurierbar. |
| `http.trustForwardedHeaders` | Boolean | `true` | `X-Forwarded-Proto`, `-Host` und `-For` vom Reverse Proxy beachten, damit sichere Cookies, OIDC-Redirect-URIs und die Passkey-Relying-Party den öffentlichen https-Ursprung sehen. Vertraut wird nur Loopback und `http.trustedProxies`; Header anderer Absender werden ignoriert. |
| `http.trustedProxies` | Liste von Zeichenketten | leer | Adressen (`172.18.0.2`) oder CIDR-Netze (`172.18.0.0/16`) der Reverse Proxys, deren Forwarded-Header beachtet werden, zusätzlich zu Loopback im Container. Setze sie für jeden Proxy: auf dem Docker-Host (das Gateway des Compose-Netzes, nicht `127.0.0.1`), in einem Container (seine Adresse oder das Subnetz des Netzes) oder auf einem anderen Rechner (seine Adresse). Wirkt nicht, solange `http.trustForwardedHeaders` `false` ist. |
| `http.localCertificate.enabled` | boolean | `false` | Liefert HTTPS auf `http.localCertificate.port` mit einem Zertifikat, das Marshal selbst erstellt und erneuert. Der einfache HTTP-Listener aus `http.urls` bleibt. Siehe [TLS und Domains](../../installation/tls-and-domains.md#marshals-eigenes-zertifikat). |
| `http.localCertificate.names` | Liste von Strings | leer | Die DNS-Namen und IP-Adressen, mit denen Browser Marshal öffnen (`marshal.lan`, `10.0.0.35`, `fd00::35`). Pflicht, solange die Funktion an ist. Das Zertifikat gilt genau für diese, und sein Root auch: eine Namensbeschränkung hindert den Root daran, für etwas anderes zu bürgen. Ein DNS-Name erlaubt auch seine Subdomains. |
| `http.localCertificate.port` | Ganzzahl | `8443` | Der HTTPS-Port im Container. Er muss sich vom Port in `http.urls` unterscheiden. |
| `http.urls` | Zeichenkette | `http://0.0.0.0:8080` | Kestrel-URLs zum Lauschen (durch Semikolon getrennt). |

## Validierung

- `http.pathBase` muss mit `/` beginnen und darf nicht mit `/` enden.
- `http.urls` ist erforderlich.
- Mit `http.localCertificate.enabled` braucht `http.localCertificate.names` mindestens einen Eintrag, jeweils ein DNS-Name oder eine IP-Adresse (kein Platzhalter, Schema oder Port), und `http.localCertificate.port` muss zwischen 1 und 65535 liegen und sich vom Port in `http.urls` unterscheiden.
- Jeder Eintrag in `http.trustedProxies` muss eine IP-Adresse oder ein CIDR-Netz sein. Ein falscher Eintrag stoppt den Start und nennt den Eintrag, zum Beispiel `http.trustedProxies[1]`.

## Lokales Zertifikat

Die Dateien liegen in `/data/tls` (Ordner Modus 700, Dateien 600) und gehören zum [Backup](../../guides/backups-and-restore.md). Ändern sich die `names`, entsteht ein neues Serverzertifikat; der Root bleibt, solange er alle neuen Namen erlaubt, sonst erstellt Marshal einen neuen Root und loggt es, und Geräte müssen den neuen installieren (`marshal tls export`). Änderungen an `http.localCertificate` brauchen einen Neustart. Ein belegter HTTPS-Port stoppt den Start wie ein belegter HTTP-Port.

## Forwarded-Header und Health

Mit `http.trustForwardedHeaders: true` meldet [`GET /api/v1/system/health`](../../reference/health-endpoints.md) die Warnung `http.forwarded_headers_unconfigured`, sobald eine Anfrage mit `X-Forwarded-For`, `-Proto` oder `-Host` von einer nicht vertrauenswürdigen Adresse eingetroffen ist, auch wenn `http.trustedProxies` oder ein `serverDomain` gesetzt ist (dann nennt der Eintrag die falsche Adresse). Die Warnung und eine Logzeile nennen jede solche Adresse, nie die Header-Werte. Eine Installation ohne Proxy sieht solche Header nie und zeigt keine Warnung. Der Proxy auf einer anderen Adresse gilt nicht als vertrauenswürdig, Marshal sieht dann den einfachen http-Ursprung und lehnt Browser-Sitzungen mit `auth.https_required` ab.

## Update von früheren Versionen

Frühere Versionen vertrauten Forwarded-Headern von jedem Absender. Jetzt wird standardmäßig nur Loopback vertraut. In Docker ist ein Proxy praktisch nie Loopback, auch nicht auf demselben Host: er braucht seine Adresse oder sein Netz in `http.trustedProxies`; siehe [Reverse Proxy](../../installation/reverse-proxy.md#dem-proxy-vertrauen).

## Verwandte Seiten

::: cards
- [Reverse Proxy](../../installation/reverse-proxy.md)
- [TLS und Domains](../../installation/tls-and-domains.md)
:::
