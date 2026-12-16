# Proposal

## Why

Home Assistant should show how Marshal is doing: cost, open approvals, background tasks and the schedule. No machine token can read any of that today, because those endpoints accept only a browser session, and the only wider scope is `admin`, which does not belong in another system's configuration. At the same time `GET /api/v1/events` accepts any valid token for every topic, including notification texts and background conversation results, so scopes do not limit what a token can read.

## What Changes

- Scopes are organized in groups (`stats`, `tasks`, `mcp`, `hooks`) that can be granted as a whole or scope by scope. A `home-assistant` preset selects everything the Home Assistant integration uses. Existing scope names stay valid.
- A token stores the individual scopes it was created with. A group that grows later never widens an existing token.
- New read-only scopes `stats:cost`, `stats:attention`, `stats:tasks` and `stats:schedule`.
- New endpoints `GET /api/v1/stats` (counts and states, only the sections the caller may read) and `GET /api/v1/stats/schedule` (upcoming runs of scheduled tasks).
- The token form in the security view shows groups with a checkbox for the group and one for each scope, plus a Home Assistant preset. `marshal tokens create --scope` accepts group and preset names.
- **BREAKING** for token clients: `GET /api/v1/events` checks a token's scopes per topic. Browser sessions are unaffected.
- Home Assistant integration 1.0.0: sensors for cost and usage, needs attention, and tasks and health; a read-only calendar of Marshal's schedule; reauthentication when a turn's token is rejected; changing the address without removing the integration; diagnostics without the token; a ready-made dashboard section in its README.

## Non-goals

- Custom Lovelace cards. The sensors work with Home Assistant's built-in cards.
- Event triggers, starting tasks and sending notifications from Home Assistant. They are recorded as issues 1 to 3 in `marshal-ha`.
- Approving or rejecting anything from Home Assistant. Only the number of open approvals is exposed.
- Printers, maintenance and CalDAV events in the stats.
- Changing the scopes of an existing token. A new token is created instead.
- A new API version. The endpoints are added to v1.

## Capabilities

### New Capabilities
- `stats`: read-only counts, states and the task schedule for dashboards of machine clients, limited by scope and free of content.

### Modified Capabilities
- `machine-tokens`: scope groups and presets, expansion at creation, the new `stats` scopes, and the grouped token form.
- `web-shell`: the live-update stream checks a token's scopes per topic.
- `ha-custom-component`: sensors, schedule calendar, reauthentication for turns, reconfiguration and diagnostics.

## Impact

- `Marshal.Abstractions` (scope catalog, stats contract, live topic scopes), `Marshal.Api` (policies, token, stats and event endpoints, CLI), `Marshal.Data` (run statistics query), `Marshal.Tasks` (schedule occurrences), `web/` (security view, generated API types).
- Public API v1: two new endpoints, one endpoint listing grantable scopes, stricter `/events` for tokens. No database migration: tokens already store a list of scopes.
- `marshal-ha`: new `sensor` and `calendar` platforms, config flow, translations, README. It must keep working with a Marshal that lacks the stats endpoints.
- Docs (English and German): machine tokens, authentication, live events, CLI and the Home Assistant component pages.
- No new packages.
