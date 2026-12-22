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
```

## Schlüssel

| Schlüssel | Typ | Standard | Beschreibung |
|---|---|---|---|
| `http.pathBase` | Zeichenkette | nicht gesetzt (leer) | Präfix jeder Route hinter einem Reverse Proxy, zum Beispiel `/marshal`. Es steht auch vor der versionierten API: `/marshal/api/v1/conversation/turns`. Die API-Version selbst ist nie konfigurierbar. |
| `http.trustForwardedHeaders` | Boolean | `true` | `X-Forwarded-Proto`, `-Host` und `-For` vom Reverse Proxy beachten, damit sichere Cookies, OIDC-Redirect-URIs und die Passkey-Relying-Party den öffentlichen https-Ursprung sehen. Vertraut wird nur Loopback und `http.trustedProxies`; Header anderer Absender werden ignoriert. |
| `http.trustedProxies` | Liste von Zeichenketten | leer | Adressen (`172.18.0.2`) oder CIDR-Netze (`172.18.0.0/16`) der Reverse Proxys, deren Forwarded-Header beachtet werden, zusätzlich zu Loopback. Setze sie, wenn der Proxy auf einem anderen Host oder in einem anderen Container läuft. Wirkt nicht, solange `http.trustForwardedHeaders` `false` ist. |
| `http.urls` | Zeichenkette | `http://0.0.0.0:8080` | Kestrel-URLs zum Lauschen (durch Semikolon getrennt). |

## Validierung

- `http.pathBase` muss mit `/` beginnen und darf nicht mit `/` enden.
- `http.urls` ist erforderlich.
- Jeder Eintrag in `http.trustedProxies` muss eine IP-Adresse oder ein CIDR-Netz sein. Ein falscher Eintrag stoppt den Start und nennt den Eintrag, zum Beispiel `http.trustedProxies[1]`.

## Forwarded-Header und Health

Mit `http.trustForwardedHeaders: true` meldet [`GET /api/v1/system/health`](../../reference/health-endpoints.md) die Warnung `http.forwarded_headers_unconfigured`, sobald eine Anfrage mit `X-Forwarded-For`, `-Proto` oder `-Host` von einer nicht vertrauenswürdigen Adresse eingetroffen ist, auch wenn `http.trustedProxies` oder ein `serverDomain` gesetzt ist (dann nennt der Eintrag die falsche Adresse). Die Warnung und eine Logzeile nennen jede solche Adresse, nie die Header-Werte. Eine Installation ohne Proxy sieht solche Header nie und zeigt keine Warnung. Der Proxy auf einer anderen Adresse gilt nicht als vertrauenswürdig, Marshal sieht dann den einfachen http-Ursprung und lehnt Browser-Sitzungen mit `auth.https_required` ab.

## Update von früheren Versionen

Frühere Versionen vertrauten Forwarded-Headern von jedem Absender. Jetzt wird standardmäßig nur Loopback vertraut. Ein Reverse Proxy auf demselben Host (Loopback) funktioniert weiter. Ein Proxy in einem anderen Container oder auf einem anderen Host braucht seine Adresse oder sein Netz in `http.trustedProxies`; siehe [Reverse Proxy](../../installation/reverse-proxy.md#dem-proxy-vertrauen).

## Verwandte Seiten

::: cards
- [Reverse Proxy](../../installation/reverse-proxy.md)
- [TLS und Domains](../../installation/tls-and-domains.md)
:::
