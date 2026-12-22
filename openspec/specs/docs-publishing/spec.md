# docs-publishing Specification

## Purpose

Publishes the documentation site so that its main path always matches the latest release, older API versions keep their docs without anyone freezing them by hand, and unreleased changes on master can still be read.

## Requirements

### Requirement: Released docs at the site root
The docs site SHALL serve the docs of the latest release tag at `/marshal/`. Docs changes on master SHALL NOT change the pages under `/marshal/` until they are released.

#### Scenario: Docs change on master
- **WHEN** a docs page is changed on master and no release follows
- **THEN** the page under `/marshal/` still shows the released text, and the page under `/marshal/next/` shows the new text

### Requirement: Older API versions frozen automatically
For every supported or deprecated API version other than the newest, the site SHALL include its docs as a version named `major.minor`, taken from the latest release tag that shipped that API version as its newest. The docs build SHALL produce these versions itself. No step by a person or agent SHALL be needed, and frozen copies SHALL NOT be committed.

#### Scenario: First release with API 1.1
- **WHEN** a release ships API 1.1, and the previous release `v0.4.0` shipped 1.0 as its newest version
- **THEN** the site shows 1.1 as the latest docs and 1.0 as an older version with the docs of `v0.4.0`

#### Scenario: Retired API version
- **WHEN** an API version is no longer supported or deprecated
- **THEN** the next docs deployment no longer includes its docs version

### Requirement: Bleeding-edge docs
The site SHALL serve the docs of the current master commit at `/marshal/next/`. Every page there SHALL show a banner saying the docs describe unreleased changes, with a link to the released docs. The released docs SHALL link to `/marshal/next/` only from the development section.

#### Scenario: Reading unreleased docs
- **WHEN** a user opens a page under `/marshal/next/`
- **THEN** a banner says the page describes unreleased changes and links to `/marshal/`

### Requirement: When the site is deployed
The site SHALL be rebuilt and deployed after every release and after every push to master that changes the docs or their inputs. A failed build of either part SHALL leave the deployed site unchanged.

#### Scenario: Broken link on master
- **WHEN** a push to master adds a broken link
- **THEN** the docs build fails and the deployed site keeps its previous state

### Requirement: Docs build without releases
Until the first release made by the release workflow exists, the site SHALL build its released part from the latest `v*` tag. Without any such tag, it SHALL build the released part from master.

#### Scenario: Only the hand-made 0.1.0 tag
- **WHEN** the docs are deployed and `v0.1.0` is the only release tag
- **THEN** `/marshal/` shows the docs of `v0.1.0` and `/marshal/next/` shows master
