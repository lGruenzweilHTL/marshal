---
icon: fa-solid fa-tag
description: "How a Marshal release is built and published, and the checks that run on every change."
---

# Release process

How a Marshal release is built and published. Three workflows exist: `.github/workflows/ci.yaml` checks every push to `master` and every pull request, `.github/workflows/docs.yaml` deploys the docs site (see [the docs site](#the-docs-site)), and `.github/workflows/release.yaml` publishes a release when `release` is pushed (see [Releasing](#releasing)).

## Versions

- App version: `<Version>` in `Directory.Build.props` (shown in the system view), or `-p:Version=<x.y.z>` at build time.
- Home Assistant component: released from its own repository, [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha), with its own version.
- API versions are separate and live in code ([API versioning](api-versioning.md)). Docs versions follow the API version, not the app version (see `CLAUDE.md`).

## The docs site

`scripts/build-docs-site.mjs` builds the whole site in one run (`.github/workflows/docs.yaml` calls it; run it locally with `node scripts/build-docs-site.mjs --out <dir>`, the site is `<dir>/public`):

- `/` holds the docs of the latest release tag (`v*`). Without any tag, it holds the current commit.
- `/<major.minor>/` holds every older API version that is still supported or deprecated, frozen from the latest tag that shipped it as its newest version. The script freezes them in temporary git worktrees, so nothing frozen is ever committed or left in the working tree.
- `/next/` holds the docs of the current commit, with a banner on every page saying they are unreleased.

A docs change on `master` therefore shows under `/next/` right away and under `/` with the next release. The docs build runs after a push to `master` that changes the docs and after every release. A failed `--strict` build deploys nothing.

## The image

The root `Dockerfile` builds one image, the API host plus the SPA:

| Stage | Does |
|---|---|
| `build` | Publishes `src/Marshal.Api` in Release, exports the OpenAPI document (`marshal --export-openapi`), copies `web/src/artifacts/highlighting/languages.json` for the code highlighter. |
| `web` | `npm ci` and `npm run build` against the exported document, so an API change the SPA does not handle fails the image build. |
| `runtime` | `aspnet:10.0` with `git` and `openssh-client`, runs as the unprivileged `app` user on port 8080, links `marshal` into `/usr/local/bin`. |

`Marshal.ExecutorHost` has its own image and is never part of this one.

## Gates

The gates are Node scripts in `scripts/` without dependencies, so they run the same way on a laptop and in CI. Run them from the repository root; `node --test 'scripts/*.test.mjs'` runs their tests.

| Gate | Command | Fails when |
|---|---|---|
| Contract | `node scripts/check-contract.mjs` | A published API version got a breaking change since the latest `v*` tag. It lists each break with its JSON path. Additions pass; a version that is new since the tag passes; without a tag the gate passes. `--base <ref>` compares against another ref, `--current <dir>` reads the current documents from another folder (default `web/openapi`). |
| Docs version | `node scripts/check-docs-version.mjs` | `version` in `clay.yaml` is not the newest API version as `major.minor`. It asks the app with `marshal --print-api-version`; `--api-version <x.y>` skips that. |
| Release preflight | `node scripts/release-preflight.mjs` | `<Version>` in `Directory.Build.props` is not `x.y.z`, tag `v<version>` exists locally or on `origin`, or `CHANGELOG.md` has no non-empty `## [<version>]` section. `--notes <file>` writes that section; `--no-remote` skips the check on `origin`. |

A breaking change to a published API version needs a new API version instead ([API versioning](api-versioning.md)). To compare every supported version with the committed documents, export them with [`marshal --export-openapi-dir`](../reference/cli.md) and pass the folder as `--current`.

## CI

`ci.yaml` runs on pushes to `master`, on pull requests against `master`, and can be called by other workflows. It has three jobs:

| Job | Runs |
|---|---|
| `dotnet` | Builds `Marshal.sln` in Release and runs every project under `tests/*.Tests`. A failing project is named in the run's annotations; the other projects still run. |
| `web` | Exports the OpenAPI document of the commit, then `npm ci`, `npm test` and `npm run build` in `web/`. |
| `gates` | The contract and docs-version [gates](#gates), `npx clay-doc@5 check`, `node --test 'scripts/*.test.mjs'`, `shellcheck` on every tracked `*.sh`, and a Docker build that is not pushed. |

Pull requests into `release` run `release-pr.yaml` instead, with the single job `release-preflight`: the [release preflight](#gates) gate, a check that the pull request comes from `master`, and a wait for `ci.yaml` on `master` for the same commit, which must pass. It builds nothing, because master's run already built and tested that commit.

Pull requests cancel their own older runs. The jobs have read-only repository access and publish nothing.

On the hosted runners the jobs take about 3 minutes (`web`), 9 minutes (`gates`) and 12 minutes (`dotnet`, most of it `Marshal.Api.Tests`). They run in parallel, so a run takes about 12 minutes.

## Releasing

A push to the `release` branch releases the version in `<Version>` of `Directory.Build.props`. People change versions and the changelog; the workflow never pushes a commit.

::: steps
1. **Verify.** Every change is archived. Diagrams and docs match the code. `master` is green.
2. **Version.** Set `<Version>` in `Directory.Build.props` to the new `x.y.z`.
3. **Changelog.** Rename `[Unreleased]` in `CHANGELOG.md` (Keep a Changelog) to `[x.y.z] - <date>` and add a fresh empty `[Unreleased]` above it. Call out migrations, new API versions and config changes; the [upgrading guide](../installation/upgrading.md) must mention them.
4. **Open a pull request.** Commit and push on `master`, then open a pull request from `master` into `release`. Its `release-preflight` check passes once the version, tag and changelog are right and CI on `master` passed for that commit. Merging it starts the release, which runs CI once more on the merge commit before it publishes.
:::

The workflow `.github/workflows/release.yaml` then runs these jobs, one release at a time (`concurrency: release`, never cancelled):

| Job | Does |
|---|---|
| `preflight` | Runs `scripts/release-preflight.mjs`. Stops when `<Version>` is not `x.y.z`, tag `v<version>` exists, or the changelog has no `## [<version>]` section. Passes the version and the section on. |
| `checks` | Calls `ci.yaml`: every .NET test project, the web tests and build, and the [gates](#gates). |
| `publish` | Pushes `ghcr.io/lgruenzweilhtl/marshal` as `<x.y.z>`, `<x.y>` and `latest` (linux/amd64, OCI labels, `VERSION` and `REVISION` build arguments). Then it pushes the tag `v<version>` and creates the GitHub Release with the changelog section as notes and the assets `install.sh` and `update.sh` (version filled in) and `compose.yaml` (`deploy/docker-compose.yml` pinned to the `<x.y.z>` image). |
| `docs` | Calls `docs.yaml`, so the new release is at `/` and the old API versions stay frozen. |

A failing job stops everything after it, so a release without green checks publishes nothing. The first release also needs the GHCR package set to public, once, by hand.

## Check that it works

- The new image starts and `GET /health` answers.
- The system view shows the new version.
- An existing `/data` volume migrates on first start.

## Related

::: cards
- [Upgrading](../installation/upgrading.md)
- [API versioning](api-versioning.md)
:::
