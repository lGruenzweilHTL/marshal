# human-auth Specification

## Purpose
How people log in: configured providers (OIDC or local with passkeys), the BFF cookie session, antiforgery, users and roles.

## Requirements

### Requirement: Configured login providers
The system SHALL support login providers configured as a list: `oidc` (authority, client id, `clientCredentialSecret`, scopes, claim mappings for subject, name and groups) and `local`. Several providers MAY be active at the same time. `GET /api/v1/auth/providers` SHALL list the active providers without authentication.

#### Scenario: Two providers
- **WHEN** config lists one `oidc` and one `local` provider
- **THEN** `/api/v1/auth/providers` returns both

### Requirement: BFF cookie session
For `oidc`, the backend SHALL act as confidential client using authorization code + PKCE and keep IdP tokens server-side. After login the browser SHALL receive only an HttpOnly, Secure, `SameSite=Lax` session cookie. The SPA SHALL start login via `/api/v1/auth/login/{provider}` and log out via `/api/v1/auth/logout`. Auth protocol callbacks (`/signin-oidc`, `/signout-callback-oidc`) SHALL be unversioned.

#### Scenario: Cookie flags
- **WHEN** an OIDC login completes
- **THEN** the response sets a cookie with HttpOnly, Secure and SameSite=Lax, and no IdP token reaches the browser

#### Scenario: Deep link after login
- **WHEN** a logged-in user opens a deep link from a push notification in the browser
- **THEN** the page loads authenticated

### Requirement: Antiforgery
All state-changing endpoints called with a cookie principal SHALL require a valid antiforgery token and SHALL NOT be reachable with GET. Browser sessions and their antiforgery tokens SHALL require HTTPS; a token request or a state-changing browser request over plain HTTP SHALL fail with the `auth.https_required` problem. State-changing endpoints under `/api/v1/auth` SHALL always apply these checks, also to a request with an `Authorization` header.

#### Scenario: Missing antiforgery token
- **WHEN** a cookie-authenticated POST arrives without an antiforgery token
- **THEN** the response is 400 and nothing changes

#### Scenario: Token requested over plain HTTP
- **WHEN** `GET /api/v1/auth/antiforgery` arrives over plain HTTP (no TLS and no trusted forwarded `https` scheme)
- **THEN** the response is 400 ProblemDetails with code `auth.https_required`, not a server error

#### Scenario: Setup with a made-up bearer header
- **WHEN** the setup endpoint is called over plain HTTP with `Authorization: Bearer x`
- **THEN** the response is 400 with code `auth.https_required`, and the owner stays unclaimed

### Requirement: One Identity user store
All human users SHALL be ASP.NET Core Identity users whose key is exposed everywhere else as `OwnerId`. OIDC logins SHALL be stored as external logins (provider + subject) and matched by subject, never by email. The same user MAY have an OIDC login and local credentials (break-glass access).

#### Scenario: Email changed at the IdP
- **WHEN** a user's email changes at the IdP but the subject stays the same
- **THEN** the login maps to the same Marshal user

### Requirement: Local provider
The `local` provider SHALL support passkeys and password fallback via ASP.NET Core Identity. While the instance owner seeded on first start is unclaimed (it has no password, passkey or external login), a first-run setup with a valid setup code SHALL claim it: it sets the owner's user name and credentials and gives it role `admin`, keeping the owner's id. Once the owner is claimed, the setup SHALL be unavailable.

#### Scenario: First run
- **WHEN** the instance owner is unclaimed, `local` is active and the setup code is valid
- **THEN** the setup page sets credentials on the instance owner and gives it role `admin`

#### Scenario: Setup after the owner is claimed
- **WHEN** the instance owner already has a password, passkey or external login
- **THEN** the setup endpoint returns 404

### Requirement: Role provisioning from claims
OIDC users SHALL get roles from group claims via configured mappings (e.g. `marshal-admins` → `admin`, `marshal-users` → `user`), re-synced on every login. A login without any mapped group SHALL be denied. An OIDC subject without an existing login SHALL claim the instance owner while the owner is unclaimed; otherwise it SHALL create a new user.

#### Scenario: Unmapped user
- **WHEN** an OIDC user without a mapped group logs in
- **THEN** login is denied and no user is created or linked

#### Scenario: Group removed
- **WHEN** an admin's `marshal-admins` group is removed at the IdP and they log in again
- **THEN** their `admin` role is removed

#### Scenario: First OIDC login claims the instance owner
- **WHEN** the instance owner is unclaimed and a new OIDC subject with a mapped group logs in
- **THEN** the subject is linked to the instance owner, which keeps its id, sessions and tokens

#### Scenario: Later OIDC subject
- **WHEN** the instance owner is claimed and a new OIDC subject with a mapped group logs in
- **THEN** a new user is created

### Requirement: Current user endpoint
`GET /api/v1/me` SHALL return the current user's id, display name, roles and scopes.

#### Scenario: Anonymous call
- **WHEN** `/api/v1/me` is called without a session
- **THEN** the response is 401

### Requirement: Setup code
Claiming the instance owner with local credentials SHALL need a one-time setup code. `marshal setup-code` SHALL create and print it while the owner is unclaimed; a new code SHALL replace the old one. Only a hash SHALL be stored, and the code SHALL NOT appear in logs. Wrong codes SHALL count for the login rate limit.

#### Scenario: Claim without a code
- **WHEN** someone on the network sends valid credentials to the setup endpoint without the code
- **THEN** the response is 400 with code `auth.setup_code_required`, and the owner stays unclaimed

#### Scenario: Claim with the code
- **WHEN** the user opens the link with the code from the installer and enters a user name and password
- **THEN** the owner is claimed, and the code no longer works

#### Scenario: Code for a claimed owner
- **WHEN** `marshal setup-code` runs and the owner is claimed
- **THEN** it prints no code and says that the admin account exists

### Requirement: Passkey management needs a browser session
Adding, listing and removing passkeys SHALL need a human cookie session; a token principal SHALL get 403 whatever its scopes. A signed-in user SHALL be able to list their passkeys (name, creation time) and remove one in the web UI. Removing a user's last way to sign in SHALL be refused with 409.

#### Scenario: Token tries to add a passkey
- **WHEN** a request with a valid machine token and a matching antiforgery token asks for passkey creation options or registers a passkey
- **THEN** the response is 403 and no passkey is stored

#### Scenario: Remove a passkey
- **WHEN** the user removes a passkey while they also have a password
- **THEN** it can no longer sign in

#### Scenario: Last way to sign in
- **WHEN** a user without a password or external login removes their only passkey
- **THEN** the response is 409 and the passkey stays

### Requirement: Password lockout
Repeated wrong passwords SHALL block password sign-in for the account for a limited time. The lockout SHALL NOT block passkey sign-in and SHALL NOT end existing sessions. A locked account, a wrong password and an unknown user name SHALL give the same response.

#### Scenario: Passkey during a lockout
- **WHEN** an account is locked by wrong passwords and its owner signs in with a passkey
- **THEN** the sign-in succeeds

#### Scenario: No user name oracle
- **WHEN** someone sends wrong passwords for an existing and for an unknown user name until the lockout
- **THEN** status and problem code are the same for both

### Requirement: Local return addresses
A return address after login SHALL be accepted only when it is a path on Marshal's origin; addresses with a scheme, host, backslash or control character SHALL be replaced by the start page.

#### Scenario: Control character
- **WHEN** the return address is `/` followed by a tab and `/evil.example`
- **THEN** the user lands on the start page
