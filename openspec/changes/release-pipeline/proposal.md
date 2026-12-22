# Proposal

## Why

Marshal has no automation besides the docs deployment. No CI runs the tests, no image is published, and releases are tagged by hand (`docs/development/release-process.md`). To install, users clone the repository and build the image themselves. Before Marshal gets more users, a release should be one push, every push to master should be checked, and installing should not need a clone or knowledge of the config format.

## What Changes

- **CI on master and pull requests** (GitHub Actions): builds the solution, runs every .NET test project and the web tests, builds the SPA, runs `clay check`, checks that no published API version got a breaking change since the last release (additions stay allowed; CLAUDE.md's API rule is reworded to match), checks that the docs version matches the newest API version, and builds the Docker image without pushing it.
- **Release on push to the `release` branch**: reads the app version from `<Version>` in `Directory.Build.props`. Fails if tag `v<version>` exists or `CHANGELOG.md` has no `## [<version>]` section. Runs the checks, pushes an amd64 image to `ghcr.io/lgruenzweilhtl/marshal` as `<x.y.z>`, `<x.y>` and `latest`, tags the commit, creates a GitHub Release with that changelog section and the `install.sh` and `compose.yaml` assets, and deploys the docs.
- **Docs publishing**: one GitHub Pages site. Released docs at `/marshal/`, built from the latest release tag. Older API versions' docs are frozen by CI from the last release tag that shipped each version, not by hand. Bleeding-edge docs from master at `/marshal/next/` with an "unreleased" banner. Docs versions keep following the public API version, never the app version.
- **`marshal init`**: an interactive setup wizard in the image. It asks for the model provider, the Home Assistant URL and token, the public domain and trusted proxies, the login provider, demo mode and optional integrations. It writes `compose.yaml` pinned to the image version, `config/` (from the embedded example config) and `secrets/` files (mode 600). Secrets never go into `config/`. It validates the result with Marshal's own config validation and has a non-interactive mode for scripts and tests.
- **`install.sh`**: a POSIX shell script for `curl -fsSL … | sh`. It checks for Docker and Compose, asks for an install folder, pulls the image and runs `marshal init` in it. The wizard runs in a throwaway container; the running instance never writes its own setup.
- **`update.sh`**: a host script placed in the install folder. It picks the newest release of the same major version (`--to` or `--major` to go further), shows the changelog, updates itself to the target release's script, and backs up with the new `marshal backup` plus copies of `compose.yaml` and `config/`. It then applies config changes through `marshal migrate-config` in a one-shot container of the new image, changes only the image tag, and waits for `/health`. On failure it rolls back to the previous files and version. Config migrations carry future major upgrades.
- **One terminal style** for `marshal init`, `install.sh` and `update.sh`, modelled on the Clay CLI: a gutter, a marker per question, collapsed answers, arrow-key choices, hidden secrets, in Marshal's ember colour. Plain text without a terminal or with `NO_COLOR`.
- `deploy/docker-compose.yml` uses the published image instead of `build:`. The installation docs describe installing from the image without a clone; building from source becomes a contributor topic.
- The manual "freeze the docs with `clay version`" steps in `CLAUDE.md` and the docs style rules are replaced by the CI freeze.

## Non-goals

- No arm64 or other non-amd64 images.
- No automatic version numbers or changelog generation from commits. Version and changelog stay human-edited on master.
- No CI that pushes commits to any branch.
- No publishing of the `Marshal.ExecutorHost` image or the `marshal-ha` component (own repository).
- No docs version per app release.
- The wizard does not create users. The first admin is still claimed on the web setup page.
- No package-manager installs (apt, Helm, Unraid templates).
- No automatic updates on a timer, and no updates started from inside the container or the web UI.
- No automatic database downgrade on rollback. Migrations stay forward-only; rollback prints the restore steps.

## Capabilities

### New Capabilities

- `release-pipeline`: CI checks on master and pull requests, the release workflow on the `release` branch, image tags, the API contract and docs-version gates.
- `docs-publishing`: how the docs site is built and deployed: released docs, versions frozen automatically per API version, and bleeding-edge docs under `/next/`.
- `instance-setup`: `install.sh` and the `marshal init` wizard, what they write, and the shared terminal style.
- `instance-update`: `update.sh`, `marshal backup` and `marshal migrate-config`: moving an install to a newer release with backup, config migration, health check and rollback.

### Modified Capabilities

None. Configuration validation, secrets and auth are reused as they are.

## Impact

- New: `.github/workflows/ci.yaml`, `.github/workflows/release.yaml`, reworked `.github/workflows/docs.yaml`, `install.sh`, `update.sh`, scripts for the release and docs checks (`scripts/`), `src/Marshal.Api/Cli/InitCommand.cs`, `BackupCommand.cs` and `MigrateConfigCommand.cs` (plus a small wizard with a testable prompt interface and a terminal renderer), config migrations in `Marshal.Core`, and tests in `Marshal.Api.Tests`.
- `Dockerfile`: embeds `deploy/config.example/` for `marshal init` and sets OCI labels from build arguments (version, revision).
- `deploy/docker-compose.yml`, the installation and upgrading docs (en and de), `docs/development/release-process.md`, `CLAUDE.md` (docs-version procedure, repo map), and `clay.yaml` (switches to `docs/latest/`, one-time move).
- GitHub: a `release` branch, GHCR package `marshal` (public), and Pages deployed from the workflow (already set up).
- No API, database or config format change.
