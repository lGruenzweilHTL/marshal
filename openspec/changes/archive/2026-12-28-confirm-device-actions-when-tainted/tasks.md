# Tasks

## 1. Guard

- [x] 1.1 Failing guard and visibility tests for the risk-guard scenarios (`GuardedToolCallPipelineTests` or guard tests with `FakeTool`); verify they fail
- [x] 1.2 Add `Acts` to the tool descriptor and the shared escalation predicate; verify 1.1 passes

## 2. Tools

- [x] 2.1 Failing MCP source tests for the three "Tools that act" scenarios, then set `Acts` from the hint; verify `Marshal.Core.Tests`
- [x] 2.2 Failing tests that the music, timer and display tools named in design.md act and their read tools do not, then mark them; verify their test projects
- [x] 2.3 Failing test that the simulated `ha.*` control tools act and the read tools do not, then update `Marshal.Demo`; verify `Marshal.Demo.Tests`
- [x] 2.4 Check that the oldest supported Home Assistant version sends the read-only hint (its source); record the result in design.md

## 3. Docs

- [x] 3.1 Update untrusted content, risk and confirmation and the security model (English and German) and the flow diagrams they include; verify `npx clay-doc@5 check`
- [x] 3.2 Add the behavior change to `CHANGELOG.md`; verify it is under Unreleased

## 4. Verification

- [x] 4.1 Run the whole suite with capped resources; verify all projects pass
