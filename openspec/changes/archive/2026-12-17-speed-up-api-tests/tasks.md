# Tasks

## 1. Free finished hosts

- [x] 1.1 Add a failing test: disposed API hosts can be garbage collected
- [x] 1.2 Add failing tests for `HookRateLimiter`: limit per token, separate tokens, unusable after dispose (not the new window: the .NET limiter takes no `TimeProvider`, so a test would wait a minute)
- [x] 1.3 Add `HookRateLimiter` and use it in an endpoint filter on `POST /hooks/{source}`; remove `AddRateLimiter` and `UseRateLimiter`
- [x] 1.4 Check the 429 response body and code in the existing API test; `HookApiTests` pass

## 2. Migrate once per test process

- [x] 2.1 Add failing tests: a host starts from the migrated template without applying migrations; with `EmptyDatabase` it applies them and answers
- [x] 2.2 Add `MigratedDatabase` and copy it in `MarshalApiFactory` before the host's startup work
- [x] 2.3 `ConfigurationStageTests` still prove that a failed configuration stage creates no database

## 3. Verify and document

- [x] 3.1 Run the whole `Marshal.Api.Tests` in one process limited to 3 GB and two CPU cores; record time and peak memory against the old numbers
- [x] 3.2 Document limited test runs in `docs/development/building-and-testing.md` (English and German); `npx clay-doc@5 check` passes
- [x] 3.3 Add a line to `CHANGELOG.md`
