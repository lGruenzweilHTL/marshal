# Proposal

## Why

`Marshal.Api.Tests` cannot run as a whole on an 8 GB machine: one process grows past 5 GB and dies with `OutOfMemoryException`. A run starts about 460 in-process hosts. Each host applies all 30 migrations to an empty database (about 14,000 migrations per run), and finished hosts are never freed. The suite grows with every feature, so this has to be fixed before the next large change adds more API tests.

## What Changes

- The API tests migrate one database per test process and copy it into each host's data directory. Every test keeps its own host and its own database.
- One test still starts a host on an empty database, so the migrating start stays covered at API level.
- The per-token webhook rate limit moves from ASP.NET Core's rate limiting middleware to a limiter owned by the service container. The middleware never disposes its limiter, whose timer keeps the whole host in memory after shutdown. Limit, window, status code and error body stay the same.
- A regression test checks that a disposed host can be garbage collected.
- The contributor docs say how to run the API tests with limited resources.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

None. The requirements of `webhook-ingest` (flood control, 429 per token) are unchanged; only the implementation moves.

## Non-goals

- Sharing one host between tests of a class. It saves more time but gives up the isolation between tests.
- Squashing migrations. Installed databases need them to upgrade.
- CI workflows and release automation.
- Speeding up other test projects.

## Impact

- `src/Marshal.Api/Hooks`, `src/Marshal.Api/Hosting/MarshalApp.cs` (middleware removed).
- `tests/Marshal.Api.Tests` (`MarshalApiFactory`, new tests).
- `docs/development/building-and-testing.md` and its German translation.
- No change to the public API, configuration, database schema or dependencies.
