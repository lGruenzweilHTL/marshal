# machine-tokens Specification

## Purpose
Scoped, revocable API tokens for machine clients such as the Home Assistant integration, and the separate executor callback tokens.

## Requirements

### Requirement: Scoped API tokens
Machine clients SHALL authenticate with API tokens (`Authorization: Bearer`). Each token SHALL have an owner, a name, a set of scopes (e.g. `conversation:write`, `tasks:read`, `admin`), a kind (`standard` | `executor_callback`), optional expiry and a revocation time. Only a hash of the token SHALL be stored; the plaintext SHALL be shown once at creation.

#### Scenario: Token hash only
- **WHEN** a token is created
- **THEN** the database stores its hash, and the plaintext is returned only in the creation output

#### Scenario: Revoked token
- **WHEN** a revoked or expired token is used
- **THEN** the request is rejected with 401

### Requirement: CLI token creation
The container SHALL provide an admin CLI command (`marshal tokens create --name <name> --scope <scope>...`, plus `list` and `revoke`) that works without a web login. `--scope` SHALL also accept the name of a scope group or preset. Tokens created this way SHALL be owned by the instance owner.

#### Scenario: Create a token for Home Assistant
- **WHEN** an operator runs `marshal tokens create --name ha --scope conversation:write`
- **THEN** a token with exactly that scope is created and printed once

#### Scenario: Create a token from a preset
- **WHEN** an operator runs `marshal tokens create --name ha --scope home-assistant`
- **THEN** the token is created with the preset's individual scopes, and the output lists them

### Requirement: Token principals use the same policies
Token principals SHALL be authorized by the same ASP.NET policies as all other principals, based on their scopes.

#### Scenario: Scope check
- **WHEN** a token with only `tasks:read` calls an endpoint requiring `conversation:write`
- **THEN** the response is 403

### Requirement: Token management API and view
Users SHALL list, create and revoke their own API tokens via `/api/v1/me/tokens` and the security view. A user SHALL only grant scopes they hold themselves; a group or preset containing a scope they do not hold SHALL be rejected. The plaintext SHALL be shown once after creation. Every create and revoke SHALL be audited with the user as actor.

#### Scenario: Scope escalation attempt
- **WHEN** a user with role `user` creates a token with scope `admin`
- **THEN** the request is rejected

#### Scenario: Revoke
- **WHEN** a user revokes a token
- **THEN** the next request with that token gets 401 and an audit event `token.revoke` exists

#### Scenario: Group with a scope the user lacks
- **WHEN** a user with role `user` creates a token with the group `hooks`
- **THEN** the request is rejected and no token is created

### Requirement: Executor callback tokens are not user-managed
Tokens of kind `executor_callback` SHALL be listed read-only and SHALL NOT be creatable through the API.

#### Scenario: Create callback token via API
- **WHEN** a user tries to create a token of kind `executor_callback`
- **THEN** the request is rejected

### Requirement: Scope groups
Scopes SHALL be organized in named groups: `stats` (`stats:cost`, `stats:attention`, `stats:tasks`, `stats:schedule`), `tasks` (`tasks:read`, `tasks:write`), `mcp` (`mcp:read`, `mcp:write`) and `hooks` (every webhook scope). Each scope SHALL belong to at most one group. `conversation:write`, `aitasks:write` and `admin` SHALL stand alone. Scope names that existed before groups SHALL stay valid.

#### Scenario: Grant a group
- **WHEN** a token is created with the scope name `stats`
- **THEN** the token carries the four `stats:` scopes

#### Scenario: Existing token
- **WHEN** a token created before groups existed calls an endpoint its scope allows
- **THEN** the request succeeds as before

### Requirement: Scope presets
The system SHALL offer the preset `home-assistant`, which selects `conversation:write`, `aitasks:write` and the `stats` group. No group or preset SHALL contain `admin`.

#### Scenario: Home Assistant preset
- **WHEN** a token is created with the scope name `home-assistant`
- **THEN** the token carries `conversation:write`, `aitasks:write` and the four `stats:` scopes, and nothing else

### Requirement: Scopes are fixed at creation
Group and preset names SHALL be resolved to individual scopes when a token is created, and the token SHALL store only those. A scope added to a group or preset later SHALL NOT be granted to existing tokens.

#### Scenario: Group grows
- **WHEN** a token was created from the group `stats` and a later version adds a scope to that group
- **THEN** the token does not carry the added scope

### Requirement: Grantable scopes
`GET /api/v1/me/tokens/scopes` SHALL list the groups, the standalone scopes and the presets that the signed-in user can grant. An entry the user can grant only in part SHALL list only the scopes the user holds, except presets, which SHALL be left out unless the user holds all their scopes.

#### Scenario: Role user
- **WHEN** a user with role `user` requests the list
- **THEN** it contains neither `admin` nor the `hooks` group, and it contains the `home-assistant` preset

### Requirement: Grouped token form
The security view SHALL show each scope group with one checkbox for the group and one for each of its scopes, with a short explanation of each scope in the interface language. The group's checkbox SHALL select or clear all its scopes and SHALL show a mixed state when only some are selected. Choosing a preset SHALL select its scopes, and each SHALL stay individually removable.

#### Scenario: Switch off one scope
- **WHEN** the user chooses the Home Assistant preset, clears `stats:cost` and creates the token
- **THEN** the `stats` checkbox shows the mixed state and the token carries the preset's scopes without `stats:cost`
