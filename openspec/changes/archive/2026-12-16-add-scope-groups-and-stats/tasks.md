# Tasks

Every implementation task starts with its failing test.

## 1. Scope catalog

- [x] 1.1 Add the four `stats:` scopes and `ScopeCatalog` (standalone scopes, groups, presets, expansion) to `Marshal.Abstractions`; tests verify that each scope is in at most one group, every scope in `ApiScopes.All` is in the catalog, and no group or preset contains `admin`
- [x] 1.2 Expand group and preset names in `POST /me/tokens` before the held-scope check; API tests cover a group, the preset, `hooks` as role `user` and an unknown name
- [x] 1.3 Expand names in `marshal tokens create`; CLI tests verify the stored and printed individual scopes
- [x] 1.4 Add `GET /me/tokens/scopes`, reduced to what the user holds; API tests cover roles `user` and `admin`
- [x] 1.5 Update the machine tokens, authentication and CLI docs (English and German); `npx clay-doc@5 check` reports no problems

## 2. Live events

- [x] 2.1 Add `TokenScope` to `LiveTopic` and set it where topics are registered; a test lists every registered topic with its expected scope
- [x] 2.2 Check token scopes per topic in `GET /events`; API tests cover an allowed topic, a refused one, a mixed request, an `admin` token and a browser session
- [x] 2.3 Update the live events docs (English and German) with the topic table and the breaking change; `npx clay-doc@5 check` reports no problems

## 3. Stats

- [x] 3.1 Add the run statistics query (count, failures, median time to first reply); data tests cover the time zone boundary, no runs and another owner's runs
- [x] 3.2 Add count methods for unread inbox items and open suggestions where missing; data tests cover consumed and expired entries
- [x] 3.3 Add `IStatsReader` and `StatsReader`; unit tests with fakes verify each section and that sections not requested are not read
- [x] 3.4 Add the `any-stats` policy with its credential mapping and `GET /stats`; API tests cover all sections, one missing scope, no stats scope and another owner's data
- [x] 3.5 Add a test that the stats response contains no text of an open approval, notification, task or health warning

## 4. Schedule

- [x] 4.1 Add `ITaskSchedule` and `TaskSchedule`; unit tests cover cron across a daylight saving change, `at`, event-driven tasks, system jobs, past runs and the 500-run limit
- [x] 4.2 Add `GET /stats/schedule` with range validation; API tests cover the scope, the 62-day limit, a reversed range and an unnamed task

## 5. Web token form

- [x] 5.1 Export the OpenAPI document and regenerate the API types; `npm run build` passes
- [x] 5.2 Build the grouped scope selection with mixed state, preset button and German and English explanations; component tests cover selecting a group, clearing one scope and the created request
- [x] 5.3 Update the preview scenarios and run the screenshot sweep; check the security view on desktop and phone in light and dark

## 6. Home Assistant integration (`marshal-ha`)

- [x] 6.1 Add the stats and schedule calls to the client; tests cover success, 401, 403, 404 and unreachable
- [x] 6.2 Add the coordinator and runtime data; tests verify that the entry loads with an old token, an older Marshal and an unreachable Marshal
- [x] 6.3 Add sensors and binary sensors with German and English names; tests verify entities per section, removal of entities after a narrower token and unavailable states
- [x] 6.4 Add the currency option; tests verify the unit with and without it
- [x] 6.5 Add the schedule calendar; tests verify a range, the current event and an unnamed task
- [x] 6.6 Start reauthentication from rejected turns and stats requests, with the required scope depending on the cause; tests cover a revoked token and a token without `aitasks:write`
- [x] 6.7 Add reconfiguration and diagnostics; tests verify unchanged entity ids, the error for a wrong address and the redaction
- [x] 6.8 Add the token command with the preset, the sensor list and the dashboard section to the README, and update the component docs in this repository (English and German); the dashboard section loads in a test Home Assistant

## 7. Integration check

- [x] 7.1 Run all .NET tests, the web tests and build, and the `marshal-ha` tests; all pass
- [x] 7.2 Connect a local Home Assistant to a demo-mode Marshal with a preset token; sensors and calendar show values, and the token without `stats:cost` shows no cost entities

## Workflow follow-up

- Release Marshal, then bump `marshal-ha` to 1.0.0 and release it, after the user's approval.
- Update the architecture diagram only if a project reference changes.
- Archive the change.
