# Tasks

Every behaviour gets its failing test first. Docs (English and German), OpenAPI export and diagrams change with the code they describe.

## 1. Access and untrusted content (backend)

- [x] 1.1 Failing API tests, then passkey endpoints behind the human policy; a token with a matching antiforgery token gets 403
- [x] 1.2 Failing tests, then passkey list and remove with the last-credential rule
- [x] 1.3 Failing tests, then the lockout for passwords only and one answer for wrong, unknown and locked
- [x] 1.4 Failing tests, then control characters in return addresses
- [x] 1.5 Failing tests, then wrapping and taint of MCP error results
- [x] 1.6 Failing tests, then the fingerprint in MCP tool decisions and the definition check of frozen calls
- [x] 1.7 Failing tests, then the address filter of the RSS full-text fetcher
- [x] 1.8 Export OpenAPI, regenerate the web types, contract check, docs

## 2. Executor host, tasks and approvals (backend)

- [x] 2.1 Failing tests with a planted hook, fsmonitor, filter and nested repository, then the sandbox clone and trusted collection
- [x] 2.2 Failing tests, then container limits and draining of error output
- [x] 2.3 Failing tests, then recurring tasks after a failure, with one notification
- [x] 2.4 Failing tests, then the kill switch that keeps schedules
- [x] 2.5 Failing tests, then approvals independent of the request, failure payload, start-up pass and task tool policy
- [x] 2.6 Docs and flow diagrams

## 3. Chat, inbox and shell (web)

- [x] 3.1 Failing tests, then chat position, confirm bar, Stop, Copy, background replies, drafts, Enter on touch
- [x] 3.2 Failing tests, then live inbox and Home, badge with input requests, decided approval links
- [x] 3.3 Failing tests, then the health banner, scroll behaviour, dialog scroll lock, antiforgery retry and paged lists
- [x] 3.4 Fix the screenshot script's import

## 4. Forms, configuration and details (web)

- [x] 4.1 Failing tests, then the unsaved-changes guard in config editor, chunk editor and preferences; Pin keeps edits; failed saves keep input
- [x] 4.2 Failing tests, then config section links and the phone layout of the editor
- [x] 4.3 Passkey list and remove on the security page; expired tokens; fingerprint with MCP tool decisions
- [x] 4.4 Cost range buttons and unit note; projects phone layout; names instead of ids; music volume; durations; notification dates; webcam and artifact retry; detail views follow the route
- [x] 4.5 Update the vulnerable development packages

## 5. Finish

- [x] 5.1 Full .NET and web test runs, type check, contract, docs and OpenSpec checks
- [x] 5.2 Browser check of the audit's findings on phone and desktop
- [x] 5.3 Changelog
