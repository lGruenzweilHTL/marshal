## ADDED Requirements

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

## MODIFIED Requirements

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

### Requirement: Local provider
The `local` provider SHALL support passkeys and password fallback via ASP.NET Core Identity. While the instance owner seeded on first start is unclaimed (it has no password, passkey or external login), a first-run setup with a valid setup code SHALL claim it: it sets the owner's user name and credentials and gives it role `admin`, keeping the owner's id. Once the owner is claimed, the setup SHALL be unavailable.

#### Scenario: First run
- **WHEN** the instance owner is unclaimed, `local` is active and the setup code is valid
- **THEN** the setup page sets credentials on the instance owner and gives it role `admin`

#### Scenario: Setup after the owner is claimed
- **WHEN** the instance owner already has a password, passkey or external login
- **THEN** the setup endpoint returns 404
