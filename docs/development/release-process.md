---
icon: fa-solid fa-tag
description: "How a Marshal release is built and published; there is no release automation yet."
---

# Release process

How a Marshal release is built and published. There is no release automation yet: the only workflow, `.github/workflows/docs.yaml`, deploys the docs site. No CI runs tests or publishes images; releases are tagged by hand.

## Versions

- App version: `<Version>` in `Directory.Build.props` (shown in the system view), or `-p:Version=<x.y.z>` at build time.
- Home Assistant component: released from its own repository, [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha), with its own version.
- API versions are separate and live in code ([API versioning](api-versioning.md)). Docs versions follow the API version, not the app version (see `CLAUDE.md`).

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

## Release checklist

::: steps
1. **Verify.** Every change is archived. All .NET test projects, `npm test`, and `npm run build` pass. Diagrams and docs match the code.
2. **Version.** Set the app version.
3. **Changelog.** Move the `[Unreleased]` entries of `CHANGELOG.md` (Keep a Changelog) under the new version. Call out migrations, new API versions and config changes; the [upgrading guide](../installation/upgrading.md) must mention them.
4. **Build and tag.** `docker build -t marshal:<version> .`, `git tag v<version>`, push both.
:::

## Check that it works

- The new image starts and `GET /health` answers.
- The system view shows the new version.
- An existing `/data` volume migrates on first start.

## Related

::: cards
- [Upgrading](../installation/upgrading.md)
- [API versioning](api-versioning.md)
:::
