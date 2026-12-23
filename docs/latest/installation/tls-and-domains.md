---
icon: fa-solid fa-lock
order: 50
description: "Choose a hostname and certificate so browsers, passkeys and push links work."
---

# TLS and domains

Choose a hostname and certificate so browsers, passkeys and push links work.

## Why it matters

- Browser sessions need HTTPS ([reverse proxy](reverse-proxy.md)).
- Passkeys bind to a domain. By default Marshal uses the request host. Set `serverDomain` on the `local` provider when the proxy does not validate the host header:

```yaml
auth:
  providers:
    - name: local
      type: local
      serverDomain: marshal.example.com
```

- An OIDC provider needs the redirect URI `https://<host>/signin-oidc/<provider name>`. Include any path prefix.
- Push notification links use `notifications.publicUrl`. Displays fetch media from `displays.mediaBaseUrl`, which a TV must reach; plain HTTP on the LAN is often best for them.
- Changing the domain invalidates existing passkeys.

The installer asks which way you want ([the three ways](installer-questions.md#5-how-you-open-marshal)). What the certificate protects, and what it does not: [security notes](../concepts/security-model.md#the-installer-and-the-first-login).

## Options

| Setup | Certificate |
|---|---|
| Public domain | Let's Encrypt in Caddy or Traefik (HTTP or DNS challenge) |
| Home domain, no public access | DNS challenge with your DNS provider, or a wildcard certificate |
| LAN only | [Marshal's own certificate](#marshals-own-certificate), or a proxy-local CA (Caddy `tls internal`); import the root certificate into your devices |
| VPN overlay | The overlay's own HTTPS feature |

Home Assistant calls Marshal with an API token, so it can use plain HTTP on the LAN or HTTPS. With a private CA, Home Assistant must trust the root.

With a proxy in front, Marshal must trust the proxy's address or the browser still counts as plain HTTP (`auth.https_required`). In Docker that address is usually the gateway or the subnet of the compose network, not `127.0.0.1`: see [Trust the proxy](reverse-proxy.md#trust-the-proxy).

## Marshal's own certificate

For a LAN without a domain or a reverse proxy, Marshal can serve HTTPS itself. It creates the certificate, keeps it in `/data/tls` and renews it.

```yaml
http:
  localCertificate:
    enabled: true
    names: [marshal.lan, 10.0.0.35]   # every name and address browsers use
```

Publish the port next to 8080 (`ports: ["8080:8080", "8443:8443"]`) and restart. Marshal then answers on `https://10.0.0.35:8443/`; plain HTTP on 8080 stays for Home Assistant and other clients with a token ([keys](../configuration/marshal-yaml/http.md)).

- **Certificate warning.** Browsers do not know the root yet and warn once per device. Print the root with `docker compose exec marshal marshal tls export > marshal-root.pem` and install it as a trusted certificate on each device ([`marshal tls export`](../reference/cli.md#marshal-tls-export)). Then the warning is gone.
- **What the root is allowed to do.** It carries a name constraint for exactly the configured names and addresses, so a stolen `/data/tls` key cannot vouch for any other site. A DNS name also permits its subdomains. Keep `/data/tls` and its [backups](../guides/backups-and-restore.md) private anyway.
- **Renewal.** The server certificate lasts 397 days and is replaced 30 days before it ends, without a restart. The root lasts 10 years.
- **Changed address.** Add the new address to `names` and restart. If the old root does not permit it, Marshal creates a new root and logs it; install the new root on your devices. A fixed address avoids this.
- **Passkeys** do not work on an IP address. Open Marshal by a name (`marshal.lan`) to use them; the web UI hides them on IP addresses.
- **Home Assistant** cannot use a private root: connect it to `http://<host>:8080`.

## Check that it works

Open `https://<host>/` without a certificate warning, sign in and add a passkey under **Security**.

## Related

::: cards
- [`auth`](../configuration/marshal-yaml/auth.md)
- [Local accounts](../guides/authentication/local-accounts.md)
:::
