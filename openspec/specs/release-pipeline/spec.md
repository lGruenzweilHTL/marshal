# release-pipeline Specification

## Purpose

Automated checks for every change to master and a one-push release that publishes a tagged Docker image, a GitHub Release and the docs, so that a release can't ship untested code or an undocumented contract change.

## Requirements

### Requirement: Checks on master and pull requests
Every push to `master` and every pull request against it SHALL run the checks: build the solution, run every .NET test project, run the web tests, build the SPA, check the docs, run the contract and docs-version gates, and build the Docker image without publishing it. A failing check SHALL fail the run.

#### Scenario: Failing test
- **WHEN** a pull request makes a test in any .NET test project fail
- **THEN** the checks fail and name the failing test project

#### Scenario: Image still builds
- **WHEN** a push to master breaks the Docker build
- **THEN** the checks fail, and no image is published

### Requirement: Published API contracts stay compatible
The checks SHALL compare the exported OpenAPI document of every supported API version with the same version at the latest release tag. A breaking change to a version that existed there SHALL fail the checks, naming the version and each break. Additions SHALL pass. Versions new since that tag, and repositories without a release tag, SHALL pass.

#### Scenario: Endpoint added to a published version
- **WHEN** a change adds an operation, a response status or an optional response field to API version 1.0, and 1.0 existed at the latest release tag
- **THEN** the contract gate passes

#### Scenario: Breaking change to a published version
- **WHEN** a change removes an operation or a response field, renames a field, changes a field's type, removes an accepted enum value or makes a request field or parameter required in API version 1.0
- **THEN** the checks fail, list each break with its JSON path, and say that a new API version is needed

#### Scenario: New API version
- **WHEN** a change adds API version 2.0 with the breaking shape and leaves 1.0 compatible
- **THEN** the contract gate passes

### Requirement: Docs version follows the API version
The checks SHALL fail when the docs version label in `clay.yaml` is not the newest supported API version as `major.minor`. The app version SHALL play no part.

#### Scenario: API version bumped without docs
- **WHEN** `ApiVersions` gains 1.1 while `clay.yaml` still says `version: "1.0"`
- **THEN** the checks fail and name both values

#### Scenario: App release without API change
- **WHEN** the app version changes from 0.2.0 to 0.3.0 and the API version stays 1.0
- **THEN** the docs-version gate passes and no docs version is added

### Requirement: Release trigger and version
A push to the `release` branch SHALL start a release of the version in `<Version>` of `Directory.Build.props`. The release SHALL stop before publishing anything when the tag `v<version>` already exists, when `CHANGELOG.md` has no `## [<version>]` section, or when any check fails.

#### Scenario: Version already released
- **WHEN** `release` is pushed with `<Version>0.2.0</Version>` and tag `v0.2.0` exists
- **THEN** the release fails without pushing an image, a tag or a GitHub Release

#### Scenario: Changelog section missing
- **WHEN** `release` is pushed with version 0.3.0 and `CHANGELOG.md` has no `## [0.3.0]` heading
- **THEN** the release fails and says which heading is missing

### Requirement: Published image
A successful release SHALL push one linux/amd64 image to `ghcr.io/lgruenzweilhtl/marshal` with the tags `<x.y.z>`, `<x.y>` and `latest`. The image SHALL carry OCI labels for version, source revision and source repository, and the app inside SHALL report the released version.

#### Scenario: Tags of a release
- **WHEN** version 0.2.0 is released
- **THEN** `ghcr.io/lgruenzweilhtl/marshal:0.2.0`, `:0.2` and `:latest` point to the same image digest

#### Scenario: Version in the app
- **WHEN** the released image runs
- **THEN** the system view shows version 0.2.0

### Requirement: Tag and GitHub Release
After the image is pushed, the release SHALL create the tag `v<version>` on the released commit and a GitHub Release for it. The release notes SHALL be the matching `CHANGELOG.md` section, and the release SHALL include `install.sh`, `update.sh` and a `compose.yaml` that refers to the `<x.y.z>` image.

#### Scenario: Release notes
- **WHEN** version 0.2.0 is released
- **THEN** the GitHub Release `v0.2.0` shows the `## [0.2.0]` section of the changelog and lists `install.sh`, `update.sh` and `compose.yaml` as assets

### Requirement: No commits from automation
The checks and the release SHALL NOT push commits to any branch. Version numbers and the changelog SHALL be changed only by commits from people.

#### Scenario: Release run
- **WHEN** a release succeeds
- **THEN** the only new refs are the tag `v<version>` and the image tags
