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
  localCertificate:
    enabled: true
    names: [marshal.lan, 10.0.0.35]
```

## Keys

| Key | Type | Default | Description |
|---|---|---|---|
| `http.pathBase` | string | unset (empty) | Prefix of every route behind a reverse proxy, for example `/marshal`. It prefixes the versioned API too: `/marshal/api/v1/conversation/turns`. The API version itself is never configurable. |
| `http.trustForwardedHeaders` | boolean | `true` | Honor `X-Forwarded-Proto`, `-Host` and `-For` from the reverse proxy, so secure cookies, OIDC redirect URIs and the passkey relying party see the public https origin. Only loopback and `http.trustedProxies` are trusted; headers from any other sender are ignored. |
| `http.trustedProxies` | list of strings | empty | Addresses (`172.18.0.2`) or CIDR networks (`172.18.0.0/16`) of the reverse proxies whose forwarded headers are honored, besides loopback inside the container. Set it for every proxy: on the Docker host (the gateway of the compose network, not `127.0.0.1`), in a container (its address or the network's subnet) or on another machine (its address). Ignored while `http.trustForwardedHeaders` is `false`. |
| `http.localCertificate.enabled` | boolean | `false` | Serve HTTPS on `http.localCertificate.port` with a certificate Marshal creates and renews itself. The plain HTTP listener of `http.urls` stays. See [TLS and domains](../../installation/tls-and-domains.md#marshals-own-certificate). |
| `http.localCertificate.names` | list of strings | empty | The DNS names and IP addresses browsers use to open Marshal (`marshal.lan`, `10.0.0.35`, `fd00::35`). Required while the feature is on. The certificate is valid for exactly these, and so is its root: a name constraint stops the root from vouching for anything else. A DNS name also permits its subdomains. |
| `http.localCertificate.port` | integer | `8443` | The HTTPS port inside the container. It must differ from the port in `http.urls`. |
| `http.urls` | string | `http://0.0.0.0:8080` | Kestrel listen URLs (semicolon separated). |

## Validation

- `http.pathBase` must start with `/` and not end with `/`.
- `http.urls` is required.
- With `http.localCertificate.enabled`, `http.localCertificate.names` needs at least one entry, each a DNS name or an IP address (no wildcard, scheme or port), and `http.localCertificate.port` must be 1 to 65535 and differ from the port in `http.urls`.
- Every `http.trustedProxies` entry must be an IP address or a CIDR network. A bad entry stops startup and names the entry, for example `http.trustedProxies[1]`.

## Local certificate

The files live in `/data/tls` (folder mode 700, files 600) and are part of the [backup](../../guides/backups-and-restore.md). Changing `names` creates a new server certificate; the root is kept while it permits all the new names, otherwise Marshal creates a new root and logs it, and devices must install the new one (`marshal tls export`). A restart is needed for changes to `http.localCertificate`. A taken HTTPS port stops the start like a taken HTTP port.

## Forwarded headers and health

With `http.trustForwardedHeaders: true`, [`GET /api/v1/system/health`](../../reference/health-endpoints.md) reports the warning `http.forwarded_headers_unconfigured` once a request has arrived with `X-Forwarded-For`, `-Proto` or `-Host` from a peer that is not trusted, also when `http.trustedProxies` or a `serverDomain` is set (then the entry names the wrong address). The warning and one log line name each such peer address, never the header values. A default install without a proxy never sees such headers and shows no warning. The proxy on another address is not trusted, so Marshal sees the plain http origin and refuses browser sessions with `auth.https_required`.

## Upgrading from earlier versions

Earlier versions trusted forwarded headers from any sender. Now only loopback is trusted by default. In Docker a proxy is practically never loopback, not even on the same host: it needs its address or network in `http.trustedProxies`; see [Reverse proxy](../../installation/reverse-proxy.md#trust-the-proxy).

## Related

::: cards
- [Reverse proxy](../../installation/reverse-proxy.md)
- [TLS and domains](../../installation/tls-and-domains.md)
:::
