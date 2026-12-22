---
icon: fa-solid fa-globe
description: "Listen address, reverse proxy base path and forwarded header handling."
---

# `http`

Listen address, reverse proxy base path and forwarded header handling.

## Example

```yaml
http:
  pathBase: /marshal
  trustForwardedHeaders: true
  trustedProxies:
    - 172.18.0.0/16
```

## Keys

| Key | Type | Default | Description |
|---|---|---|---|
| `http.pathBase` | string | unset (empty) | Prefix of every route behind a reverse proxy, for example `/marshal`. It prefixes the versioned API too: `/marshal/api/v1/conversation/turns`. The API version itself is never configurable. |
| `http.trustForwardedHeaders` | boolean | `true` | Honor `X-Forwarded-Proto`, `-Host` and `-For` from the reverse proxy, so secure cookies, OIDC redirect URIs and the passkey relying party see the public https origin. Only loopback and `http.trustedProxies` are trusted; headers from any other sender are ignored. |
| `http.trustedProxies` | list of strings | empty | Addresses (`172.18.0.2`) or CIDR networks (`172.18.0.0/16`) of the reverse proxies whose forwarded headers are honored, besides loopback. Set it when the proxy runs on another host or in another container. Ignored while `http.trustForwardedHeaders` is `false`. |
| `http.urls` | string | `http://0.0.0.0:8080` | Kestrel listen URLs (semicolon separated). |

## Validation

- `http.pathBase` must start with `/` and not end with `/`.
- `http.urls` is required.
- Every `http.trustedProxies` entry must be an IP address or a CIDR network. A bad entry stops startup and names the entry, for example `http.trustedProxies[1]`.

## Forwarded headers and health

With `http.trustForwardedHeaders: true`, [`GET /api/v1/system/health`](../../reference/health-endpoints.md) reports the warning `http.forwarded_headers_unconfigured` once a request has arrived with `X-Forwarded-For`, `-Proto` or `-Host` from a peer that is not trusted, also when `http.trustedProxies` or a `serverDomain` is set (then the entry names the wrong address). The warning and one log line name each such peer address, never the header values. A default install without a proxy never sees such headers and shows no warning. The proxy on another address is not trusted, so Marshal sees the plain http origin and refuses browser sessions with `auth.https_required`.

## Upgrading from earlier versions

Earlier versions trusted forwarded headers from any sender. Now only loopback is trusted by default. A reverse proxy on the same host (loopback) keeps working. A proxy in another container or on another host needs its address or network in `http.trustedProxies`; see [Reverse proxy](../../installation/reverse-proxy.md#trust-the-proxy).

## Related

::: cards
- [Reverse proxy](../../installation/reverse-proxy.md)
- [TLS and domains](../../installation/tls-and-domains.md)
:::
