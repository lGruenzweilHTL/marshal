# Tasks

## 1. Export flags for CI

- [x] 1.1 Write failing tests in `Marshal.Api.Tests` for `--export-openapi-dir <dir>` (one `v<major>.json` per supported version, same content as `--export-openapi`) and `--print-api-version` (prints the newest version as `major.minor`, no server started)
- [x] 1.2 Implement both in `OpenApiExport`, and document them in `docs/reference/cli.md` (English and German); verify 1.1 passes and `clay check` is clean

## 2. Gate scripts

- [x] 2.1 Write failing `node --test` table tests in `scripts/check-contract.test.mjs`: every breaking rule in design D3 (removed operation or status, new required request field or parameter, removed request enum value, narrowed type, removed or no-longer-required response field, changed response type, unknown changed construct fails closed), every allowed addition, `$ref` resolution, and the real `v0.1.0` → current `web/openapi/v1.json` diff passing
- [x] 2.2 Implement `scripts/check-contract.mjs` (latest `v*` tag, `--base <ref>`, no tag means pass, breaks listed with JSON paths); verify 2.1 passes
- [x] 2.3 Write failing tests for `scripts/release-preflight.mjs` (SemVer parse from `Directory.Build.props`, existing tag, missing `## [x.y.z]` section, section text extracted up to the next heading) and `scripts/check-docs-version.mjs` (match, mismatch naming both values)
- [x] 2.4 Implement both scripts; verify 2.3 passes, and that running them on the current tree gives `0.1.0` with an existing-tag failure and a docs-version mismatch until task 4.2 lands
- [x] 2.5 Describe every gate and how to run it locally in `docs/development/release-process.md` and `building-and-testing.md` (English and German); verify `clay check`

## 3. CI workflow

- [x] 3.1 Look up the current major versions of `actions/checkout`, `setup-dotnet`, `setup-node`, `cache` and the `docker/*` actions, and pin them in a new `.github/workflows/ci.yaml` with the jobs `dotnet`, `web` and `gates` (design D1), triggered by push to master, pull requests and `workflow_call`
- [x] 3.2 Add `shellcheck` for `*.sh` and `node --test 'scripts/*.test.mjs'` to `gates`; verify by pushing a branch with a deliberately failing test and seeing the run fail on that job, then reverting the test
- [x] 3.3 Verify a green run on master, and note the run time per job in `release-process.md`

## 4. Docs site: released, frozen and next

- [x] 4.1 Check in the Clay 5 docs, and with a local build, how `head.link` resolves relative URLs under `CLAY_BASE_URL`, and whether a banner can be injected per build; record the outcome in design.md D5 (or switch to the `CLAY_TITLE` fallback)
- [x] 4.2 Move the docs into `docs/latest/` (`npx clay-doc@5 version --yes` first run, as a separate commit), set `version: "1.0"` in `clay.yaml`, move the `head` tags (with the `marshal.css` link, now under `/docs/`) into `head.yaml` for the build script to adapt, and ignore frozen copies in `.gitignore`; verify `clay check` and `check-docs-version.mjs` pass
- [x] 4.3 Update every path into `docs/` (CLAUDE.md repository map and diagrams section, `docs-style.md`, `diagrams/README.md`, `scripts/docs-openapi.mjs`, `editURL`) and replace CLAUDE.md's 4-step docs-version procedure with the CI rule (design D4), together with the reworded API rule ("never make a breaking change to a published version") in CLAUDE.md and the API versioning docs page; verify `clay check` and a grep for `docs/` paths that do not exist
- [x] 4.4 Write `scripts/build-docs-site.mjs` (design D5) with a `node --test` case using a temporary git repository with two tags and two API versions, which checks `/`, `/1.0/` and `/next/` in the output and that nothing frozen is left in the working tree
- [x] 4.5 Switch `docs.yaml` to the script (push to master on docs inputs, `workflow_call`, `workflow_dispatch`), add the `/next/` link to the development index (English and German); verify a deployment shows `v0.1.0` docs at `/marshal/`, master at `/marshal/next/` with the banner, and both pass `--strict`

## 5. Image

- [x] 5.1 Add `ARG VERSION`/`REVISION` with `-p:Version`, OCI labels, and the embedded `config.example` at `/app/config.example` to the `Dockerfile`; verify `docker build --build-arg VERSION=0.0.0-test .` and that the system view of the running image shows `0.0.0-test`
- [x] 5.2 Switch `deploy/docker-compose.yml` to `ghcr.io/lgruenzweilhtl/marshal:latest` (build from source as a commented alternative), and update the Docker Compose, upgrading and uninstall pages (English and German) to install from the image without a clone; verify `docker compose config` and `clay check`

## 6. `marshal init`

- [x] 6.1 Add `ISetupPrompter`, `ISetupWriter` and `ITerminal` with a scripted fake prompter, an in-memory writer and a recording fake terminal in `Marshal.Testing`
- [x] 6.2 Write failing `TerminalRenderer` tests against the fake terminal: title, gutter, open and collapsed questions, arrow-key selection, hidden secret input, warning, error and summary lines; 24-bit and 256-color codes by `COLORTERM`; plain numbered prompts and no escape codes with `NO_COLOR` or without a TTY
- [x] 6.3 Implement `TerminalRenderer` and `ConsolePrompter` (design D7, Look); verify 6.2 passes, and look at a real run in a terminal next to `npx clay-doc@5 check` to compare the style
- [x] 6.4 Write failing wizard tests: question order and defaults, input re-asked on invalid values (URL, proxy address or CIDR, model names), demo-only path, OIDC and local paths, `--non-interactive` with an answers file and the missing-answer list, secrets never accepted as option values
- [x] 6.5 Implement `SetupWizard` and `AnswersPrompter`; verify 6.4 passes
- [x] 6.6 Write failing `SetupRenderer` tests: `marshal.yaml` from the embedded example with comments kept (through `IYamlPatcher`), secret names only in `config/`, one secret file per secret with mode 600 and the image's `app` owner, `compose.yaml` pinned to the version with Docker secrets wired, existing files kept unless confirmed or `--force`
- [x] 6.7 Implement `SetupRenderer` and `FileSetupWriter`; verify 6.6 passes
- [x] 6.8 Write failing tests that `SetupValidator` reports the same errors as `ConfigurationStage.Check` for a broken written config (key named, non-zero exit) and passes for every wizard path in 6.4
- [x] 6.9 Implement `SetupValidator` and `InitCommand` (also writing `update.sh`), and dispatch `init` in `MarshalCli`; verify 6.8 passes and `docker run --rm -it -v ./tmp:/out <image> init --out /out` produces a folder where `docker compose up` starts Marshal and `/health` answers
- [x] 6.10 Document `marshal init` in `docs/reference/cli.md` and the quick start (English and German); verify `clay check`

## 7. `install.sh`

- [x] 7.1 Write `install.sh` (design D8), with the shared `scripts/style.sh` printing the same gutter and markers: Docker and Compose checks, install folder, `MARSHAL_VERSION` placeholder, prompts from `/dev/tty`, commands printed before running, no root unless `--allow-root`, start only on confirmation; verify `shellcheck` is clean
- [x] 7.2 Verify on a clean Debian container with Docker: `curl -fsSL file://…/install.sh | sh` runs the wizard interactively, a host without Docker gets the error with the docs link and no files written, and the resulting folder starts with `docker compose up -d`
- [x] 7.3 Put `install.sh` first in the installation docs and the README quick start (English and German); verify `clay check`

## 8. Updates

- [x] 8.1 Write failing tests for `marshal backup`: the same contents as `system-backup`, the `-manual` or `-<label>` suffix, the folder printed, not pruned by `backupCopies`, works while the host runs
- [x] 8.2 Implement `BackupCommand` on the existing backup job and document it in `docs/reference/cli.md` and the backups guide (English and German); verify 8.1 passes and `clay check`
- [x] 8.3 Write failing tests for `ConfigMigrationRunner` with a test-only sample migration: order by version, range selection, comments and other edits kept, change list, idempotent second run, validation failure returns the key, nothing written on failure
- [x] 8.4 Implement `IConfigMigration`, the runner and `MigrateConfigCommand` (`--from`, `--dir`, `--host-uid`); verify 8.3 passes; add a "how to write a config migration" section to `docs/development/` (English and German) and verify `clay check`
- [x] 8.5 Write `update.sh` (design D9) with `scripts/style.sh`, `--to`, `--major`, `--yes`, `--rollback`, self-update with `--resumed`, and an `INT`/`TERM` trap; verify `shellcheck` is clean
- [x] 8.6 Verify on a clean Debian container with Docker and two locally built images tagged as releases (a fake release list served from a file via an override variable): an update succeeds and changes only the image tag; a target image that fails its health check rolls back to the old version and prints the database restore steps; a failing backup stops with nothing changed; a higher major needs `--major`
- [x] 8.7 Write the updating guide around `update.sh` in `docs/installation/upgrading.md` (English and German), keeping the manual steps as a fallback; verify `clay check`

## 9. Release workflow

- [x] 9.1 Write `.github/workflows/release.yaml` (design D1, D2, D6): `preflight`, `checks` via `ci.yaml`, `publish` (buildx push of three tags with `VERSION`/`REVISION`, `git tag`, GitHub Release with the changelog section, `install.sh` and `update.sh` with the version filled in, and `compose.yaml` pinned to `x.y.z`), and `docs` via `docs.yaml`; `concurrency: release`
- [x] 9.2 Rehearsal skipped by the user's decision on 2026-12-22: running a test version through `release.yaml` would move `latest`, publish a normal Release and make the docs root follow the test tag. The first real release (0.2.0) is the first full run; a failure half way is fixed with a patch release
- [x] 9.3 Create the `release` branch from master; describe the release steps (bump `<Version>`, date the changelog section, merge into `release`, push) in `release-process.md` (English and German) in place of the hand-made checklist; verify `clay check`

## 10. Integration checks

- [x] 10.1 Run all .NET test suites (with the resource caps on the devbox), `npm test`, `npm run build`, `node --test 'scripts/*.test.mjs'`, `shellcheck install.sh update.sh` and `clay check`; verify everything passes and `openspec validate release-pipeline --strict` is clean
- [x] 10.2 Add the CHANGELOG entries (published image, `marshal init`, `install.sh`, `update.sh`, `marshal backup`, docs under `/next/`) and update the package diagrams if project references changed

## Workflow follow-up

- First automated release: bump `<Version>` to `0.2.0`, date the `[0.2.0]` changelog section, merge master into `release` and push; make the GHCR package public afterwards.
- Archive the change and sync its specs after review.
