---
icon: fa-solid fa-shuffle
order: 40
description: "Put a TLS reverse proxy in front of Marshal, with or without a path prefix, for Traefik, Caddy or nginx."
---

# Reverse proxy

Put a TLS reverse proxy in front of Marshal, with or without a path prefix, for Traefik, Caddy or nginx.

The installer can set this up for you: choose "behind my existing reverse proxy" and say where the proxy runs ([the question](installer-questions.md#5-how-you-open-marshal)). With "through a domain" it adds Caddy itself.

## Before you start

- Marshal reachable from the proxy on port 8080.
- A hostname and certificate ([TLS and domains](tls-and-domains.md)).

## What Marshal expects

- **HTTPS at the browser.** The session and antiforgery cookies are `Secure`. Without HTTPS, browser requests fail with `auth.https_required`.
- **Forwarded headers.** With `http.trustForwardedHeaders: true` (default) Marshal honours `X-Forwarded-For`, `-Proto` and `-Host` from loopback (inside the container) and from the addresses in `http.trustedProxies`, so cookies, OIDC redirect URIs and the passkey relying party see the public https origin. Headers from any other sender are ignored. Pass the original `Host`. See [Trust the proxy](#trust-the-proxy).
- **No response buffering** for the server-sent event streams: `POST /api/v1/conversation/turns` and `GET /api/v1/events`. Buffering delays spoken replies and live updates.
- **No WebSockets.** Marshal exposes no WebSocket endpoint to clients, so no upgrade headers are needed.

## Trust the proxy

Marshal trusts forwarded headers only from loopback and from `http.trustedProxies`. In Docker, loopback is only the container itself, so a proxy is practically never loopback: add the address Marshal sees the proxy connect from. It depends on where the proxy runs.

| Where the proxy runs | Entry in `http.trustedProxies` |
|---|---|
| On the Docker host, connecting to `127.0.0.1:8080` or `localhost:8080` (the published port) | The **gateway of Marshal's Docker network**, for example `172.18.0.1`. Docker forwards the connection, so Marshal sees the gateway address, not `127.0.0.1`. |
| In a container on the same Docker network as Marshal (the Caddy container of the same `compose.yaml`) | The proxy's **address or the network's subnet**, for example `172.18.0.0/24`. |
| In a container on another Docker network | Attach the proxy to Marshal's network (`networks:` in both files) and use the previous row. Connecting through the published port instead is the first row. |
| On another machine | Its **IP address**, as Marshal sees it, for example `10.0.0.20`. |

Find the values on the host:

```sh
# gateway of Marshal's network (compose project "marshal", network "default")
docker network inspect marshal_default --format '{{(index .IPAM.Config 0).Gateway}}'
# subnet of the same network
docker network inspect marshal_default --format '{{(index .IPAM.Config 0).Subnet}}'
```

```yaml
http:
  trustedProxies:
    - 172.18.0.1   # host proxy through 127.0.0.1: the gateway of the compose network
```

An entry is an IP address or a CIDR network; a bad entry stops startup. Docker picks the subnet of a compose network when it first creates it, so pin it (`ipam` in `compose.yaml`) when you use an address or a subnet, or the entry breaks the day the network is recreated. If you are not sure which address applies, open Marshal once through the proxy: the log and the health warning name the exact address ([below](#when-it-does-not-match)).

> [!WARNING]
> Trust only what you need: the proxy's address or a small subnet, never `0.0.0.0/0` or your whole LAN. Whoever may connect from a trusted address can claim any client address and the `https` scheme with forged headers. On Docker Desktop (macOS, Windows) and in rootless Docker, every client of a published port can appear as the gateway; there the gateway entry trusts all of them, so put the proxy in a container on Marshal's network and trust that network's subnet (and do not publish port 8080 to the LAN).

### When it does not match

Without the right entry Marshal sees plain http: browser sessions fail with `auth.https_required`. The log and `GET /api/v1/system/health` (warning `http.forwarded_headers_unconfigured`) then name the address the proxy connects from; put exactly that address, or its network, into `http.trustedProxies`. This also holds when `http.trustedProxies` or a `serverDomain` is already set: the warning means the entry does not match. Without a proxy no such headers arrive and there is no warning.

> [!WARNING]
> **Upgrading.** Earlier versions trusted forwarded headers from every sender. After the update, a proxy on the Docker host, in a container or on another machine needs its `http.trustedProxies` entry, or login fails with `auth.https_required`. Only a proxy that really connects from loopback inside Marshal's own network namespace, such as the Vite dev server, keeps working.

## Path prefix

To serve Marshal under `https://example.com/marshal`:

```yaml
http:
  pathBase: /marshal
```

Marshal prefixes every route, so the conversation endpoint becomes `/marshal/api/v1/conversation/turns`. Do not strip the prefix in the proxy: Marshal needs it to write the correct `<base href>` for the web app. The health check moves to `/marshal/health`. Use the prefix in Home Assistant's Marshal URL. Without a prefix leave `pathBase` empty.

## Proxy configuration

::: tabs
== Caddy

```text
marshal.example.com {
	reverse_proxy marshal:8080 {
		flush_interval -1
	}
}
```

With a prefix, use `handle /marshal/* { reverse_proxy marshal:8080 { flush_interval -1 } }`, and do not use `handle_path`, which strips the prefix.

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

For a prefix, change `location /` to `location /marshal/` and keep `proxy_pass http://marshal:8080;` without a trailing path, so nginx forwards the prefix. Artifact uploads up to `artifacts.maxUploadMb` (default 200) need a matching `client_max_body_size 200m;`.

== Traefik

Labels on the Marshal service (Docker provider):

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

Traefik sets the forwarded headers itself. Do not add a strip-prefix middleware when you use `pathBase`.
:::

## Check that it works

```sh
curl -i https://marshal.example.com/health
curl -N -H "Authorization: Bearer <token>" "https://marshal.example.com/api/v1/events?topics=<topic>"
```

The first returns 200 with the JSON body `{"status":"healthy"}` (`degraded` also answers 200, `unhealthy` answers 503). The second streams events as they happen, not in one block.

## Related

::: cards
- [`http` configuration](../configuration/marshal-yaml/http.md)
- [Live events API](../api/live-events.md)
:::
