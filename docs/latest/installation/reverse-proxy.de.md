---
icon: fa-solid fa-shuffle
order: 40
description: "Stell einen TLS-Reverse-Proxy vor Marshal, mit oder ohne Pfadpräfix, für Traefik, Caddy oder nginx."
---

# Reverse Proxy

Stell einen TLS-Reverse-Proxy vor Marshal, mit oder ohne Pfadpräfix, für Traefik, Caddy oder nginx.

## Bevor du anfängst

- Marshal ist vom Proxy auf Port 8080 erreichbar.
- Ein Hostname und ein Zertifikat ([TLS und Domains](tls-and-domains.md)).

## Was Marshal erwartet

- **HTTPS im Browser.** Die Sitzungs- und Antiforgery-Cookies sind `Secure`. Ohne HTTPS schlagen Browser-Anfragen mit `auth.https_required` fehl.
- **Forwarded-Header.** Mit `http.trustForwardedHeaders: true` (Standard) beachtet Marshal `X-Forwarded-For`, `-Proto` und `-Host` von Loopback und von den Adressen in `http.trustedProxies`, damit Cookies, OIDC-Redirect-URIs und die Passkey-Relying-Party den öffentlichen HTTPS-Ursprung sehen. Header anderer Absender werden ignoriert. Reich den ursprünglichen `Host` weiter. Siehe [Dem Proxy vertrauen](#dem-proxy-vertrauen).
- **Keine Pufferung von Antworten** für die Server-Sent-Event-Streams: `POST /api/v1/conversation/turns` und `GET /api/v1/events`. Pufferung verzögert gesprochene Antworten und Live-Updates.
- **Keine WebSockets.** Marshal bietet Clients keinen WebSocket-Endpunkt an, Upgrade-Header sind also nicht nötig.

## Dem Proxy vertrauen

Marshal vertraut Forwarded-Headern nur von Loopback und von `http.trustedProxies`. Läuft der Proxy auf demselben Host und verbindet sich über `127.0.0.1`, musst du nichts setzen. Sonst trag die Adresse oder das Netz des Proxys ein:

```yaml
http:
  trustedProxies:
    - 172.18.0.0/16   # das Docker-Netz des Proxy-Containers
```

Die Adresse findest du mit `docker network inspect <Netz>` (das Subnetz) oder als LAN-Adresse des Proxy-Hosts. Ein Eintrag ist eine IP-Adresse oder ein CIDR-Netz; ein falscher Eintrag stoppt den Start.

Ohne den passenden Eintrag sieht Marshal einfaches http: Browser-Sitzungen schlagen mit `auth.https_required` fehl. Das Log und `GET /api/v1/system/health` (Warnung `http.forwarded_headers_unconfigured`) nennen dann die Adresse, von der der Proxy verbindet; genau diese Adresse oder ihr Netz gehört in `http.trustedProxies`. Das gilt auch, wenn `http.trustedProxies` oder ein `serverDomain` schon gesetzt ist: die Warnung heißt, dass der Eintrag nicht passt. Ohne Proxy treffen solche Header nie ein, dann gibt es keine Warnung.

> [!WARNING]
> **Update.** Frühere Versionen vertrauten Forwarded-Headern von jedem Absender. Nach dem Update braucht ein Proxy in einem anderen Container oder auf einem anderen Host seinen Eintrag in `http.trustedProxies`, sonst scheitert die Anmeldung mit `auth.https_required`. Ein Proxy auf Loopback, etwa der Vite-Entwicklungsserver, funktioniert weiter.

## Pfadpräfix

So stellst du Marshal unter `https://example.com/marshal` bereit:

```yaml
http:
  pathBase: /marshal
```

Marshal setzt das Präfix vor jede Route, der Konversationsendpunkt wird also zu `/marshal/api/v1/conversation/turns`. Entferne das Präfix nicht im Proxy: Marshal braucht es, um das richtige `<base href>` für die Web-App zu schreiben. Der Health-Check wandert nach `/marshal/health`. Nimm das Präfix in die Marshal-URL in Home Assistant auf. Ohne Präfix lässt du `pathBase` leer.

## Proxy-Konfiguration

::: tabs
== Caddy

```text
marshal.example.com {
	reverse_proxy marshal:8080 {
		flush_interval -1
	}
}
```

Mit Präfix nimmst du `handle /marshal/* { reverse_proxy marshal:8080 { flush_interval -1 } }` und nicht `handle_path`, das das Präfix entfernt.

== nginx

```text
server {
    listen 443 ssl;
    server_name marshal.example.com;
    ssl_certificate     /etc/ssl/marshal.crt;
    ssl_certificate_key /etc/ssl/marshal.key;

    location / {
        proxy_pass http://marshal:8080;
        proxy_http_version 1.1;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
        proxy_set_header Connection "";
        proxy_buffering off;
        proxy_read_timeout 1h;
    }
}
```

Für ein Präfix änderst du `location /` in `location /marshal/` und lässt `proxy_pass http://marshal:8080;` ohne Pfad am Ende, damit nginx das Präfix weiterreicht. Uploads von Artefakten bis `artifacts.maxUploadMb` (Standard 200) brauchen ein passendes `client_max_body_size 200m;`.

== Traefik

Labels am Marshal-Dienst (Docker-Provider):

```yaml
services:
  marshal:
    labels:
      - traefik.enable=true
      - traefik.http.routers.marshal.rule=Host(`marshal.example.com`)
      - traefik.http.routers.marshal.entrypoints=websecure
      - traefik.http.routers.marshal.tls.certresolver=letsencrypt
      - traefik.http.services.marshal.loadbalancer.server.port=8080
      - traefik.http.services.marshal.loadbalancer.responseforwarding.flushinterval=100ms
```

Traefik setzt die Forwarded-Header selbst. Füg keine Strip-Prefix-Middleware hinzu, wenn du `pathBase` nutzt.
:::

## Prüfen, ob es funktioniert

```sh
curl -i https://marshal.example.com/health
curl -N -H "Authorization: Bearer <token>" "https://marshal.example.com/api/v1/events?topics=<topic>"
```

Der erste Aufruf liefert 200 mit dem JSON-Body `{"status":"healthy"}` (`degraded` antwortet ebenfalls mit 200, `unhealthy` mit 503). Der zweite streamt Ereignisse, sobald sie passieren, nicht in einem Block.

## Verwandte Seiten

::: cards
- [Konfiguration von `http`](../configuration/marshal-yaml/http.md)
- [API für Live-Ereignisse](../api/live-events.md)
:::
