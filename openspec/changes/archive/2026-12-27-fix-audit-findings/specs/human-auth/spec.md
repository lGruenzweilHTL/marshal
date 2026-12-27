## ADDED Requirements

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
