---
icon: fa-solid fa-fingerprint
description: "Claim the instance owner on first start, then sign in with a passkey or a password."
---

# Sign in with a local account

Claim the instance owner on first start, then sign in with a passkey or a password.

## Before you start

- Marshal is reachable over HTTPS. Browser sessions and the antiforgery token require HTTPS; over plain HTTP the setup fails with the `auth.https_required` problem.
- `auth.providers` in `marshal.yaml` has a `local` provider:

```yaml [/config/marshal.yaml]
auth:
  providers:
    - name: local
      type: local
```

Only one `local` provider is allowed. Provider names use lowercase letters, digits and `-`. Changes to `auth` need a restart.

## Steps

::: steps
1. **Run the first-run setup**

   While the instance owner is unclaimed, anyone who reaches Marshal could claim it. The setup therefore needs a one-time setup code. The installer prints it and a link that contains it. To get a code later, or a new one, run:

   ```sh
   docker compose exec marshal marshal setup-code
   ```

   A new call replaces the old code. Marshal stores only a hash of the code and never writes it to the log.

   Open Marshal in the browser. While the instance owner is unclaimed, the setup page appears.

   1. Enter the setup code. The link from the installer fills it in.
   2. Enter a user name, an optional display name and a password of at least 12 characters.
   3. Submit.

   The setup deletes the code, sets the owner's credentials, gives the owner the role `admin`, keeps the owner's id and signs you in. After that the setup is unavailable and its endpoint answers 404.

2. **Add a passkey**

   1. Open **Settings > Security**.
   2. Under **Passkeys**, optionally name the passkey (for example "Phone") and choose **Add a passkey**.
   3. Confirm with your fingerprint, face or device PIN.

   From then on you can sign in with the passkey instead of the password. The password stays as fallback.
:::

## Check that it works

Sign out and sign in again with the passkey, then with the password.

## Sessions and lockout

- The session cookie is `marshal_session`: HttpOnly, Secure, `SameSite=Lax`. It lasts 14 days with sliding renewal.
- Five failed password attempts block password sign-in for a time. While it is blocked, even the right password gets the same `401` as a wrong one. Passkey sign-in and running sessions are not affected.
- Every state-changing request under `/api/v1/auth` needs HTTPS and an antiforgery token, also when it carries an `Authorization` header.
- The sign-in endpoints accept `auth.loginAttemptsPerMinute` requests per minute (default 10) from one client address. More get `429` with `auth.rate_limited`.
- A running session ends within 30 seconds when its user is deleted or gets different roles. The user signs in again.
- Under **Settings > Security** you can list and remove your passkeys. Removing the only way to sign in is refused. API tokens cannot manage passkeys.
- Passkeys are bound to the host name. If your reverse proxy does not validate the host header, set `serverDomain` (for example `marshal.example.com`) on the `local` provider.

## Other users

The `local` provider covers the instance owner. Marshal prepares for several users, but additional people sign in through [OIDC](oidc.md). A user can have both an OIDC login and local credentials, which gives you break-glass access if the identity provider is down.

## Troubleshooting

- "Marshal must be opened over HTTPS": use the HTTPS address ([reverse proxy](../../installation/reverse-proxy.md)).
- Setup page missing: the owner is already claimed (password, passkey or external login).
- `auth.setup_code_required` or `auth.setup_code_invalid`: run `marshal setup-code` in the container and enter the new code. Wrong codes count for the sign-in limit below.
- No passkey button on an address such as `https://10.0.0.35:8443`: a passkey cannot be bound to an IP address. Use the password, or open Marshal under a host name.
- Passkey fails on a new domain: passkeys are tied to the host name; add a new one.

## Related

::: cards
- [`auth` reference](../../configuration/marshal-yaml/auth.md)
- [Machine tokens](machine-tokens.md)
- [Security model](../../concepts/security-model.md)
:::
