# plugins Specification

## Purpose
Lets an instance gain tools and skills from small reviewable bundles that an admin approves, without changing or
rebuilding Marshal.

## Requirements

### Requirement: Plugin bundle
A plugin SHALL be a folder `/config/plugins/<id>/` with a manifest `plugin.yaml`, a script `plugin.js` when it declares tools, and optional skills under `skills/<name>/`. The manifest's `id` SHALL equal the folder name and match `[a-z][a-z0-9]*`. The manifest SHALL declare `apiVersion`, `id`, `name`, `version` and a one-line `description`, and at least one tool or skill SHALL exist. Unknown manifest keys SHALL be rejected.

#### Scenario: Valid plugin
- **WHEN** `/config/plugins/sunshade/` holds a valid `plugin.yaml` and `plugin.js`
- **THEN** the plugin is listed as waiting for approval

#### Scenario: Folder name differs
- **WHEN** `/config/plugins/sunshade/plugin.yaml` declares `id: blinds`
- **THEN** the plugin is rejected with an error naming the file and key

#### Scenario: Newer plugin API
- **WHEN** a manifest declares an `apiVersion` this Marshal version does not support
- **THEN** the plugin is rejected with an error naming the supported versions

### Requirement: Plugin files are reviewable text
A plugin SHALL contain only UTF-8 text files: at most 64 files, 256 KB each and 1 MB in total. Symbolic links SHALL be refused, and so SHALL characters that make a text read differently than it runs: text direction controls, other control characters, and line breaks that a browser does not show. Values that look like credentials SHALL be refused by the same check as other configuration text.

#### Scenario: Code behind an invisible line break
- **WHEN** a comment in `plugin.js` contains U+2028 followed by code
- **THEN** the plugin is rejected with an error naming file and line

#### Scenario: Binary file
- **WHEN** a plugin folder contains a compiled library
- **THEN** the plugin is rejected with an error naming the file

#### Scenario: Symbolic link
- **WHEN** a plugin folder contains a link to a file outside it
- **THEN** the plugin is rejected and the linked file is not read

#### Scenario: Literal secret
- **WHEN** `plugin.js` contains an API key
- **THEN** the plugin is rejected with an error naming file and line without the value

### Requirement: Plugin failures are isolated
An invalid plugin SHALL be rejected on its own with an error on the config view and a warning on `/health`. Other plugins, tool sources and built-in tools SHALL keep working. No content of a plugin folder SHALL stop Marshal from starting. When the tools of an active plugin clash with another source, its page and `/health` SHALL say so.

#### Scenario: One broken plugin
- **WHEN** one of two approved plugins gets an invalid manifest
- **THEN** its tools disappear, the error is shown, and the other plugin's tools keep working

#### Scenario: Id of an MCP server
- **WHEN** an approved plugin has the same id as a configured MCP server
- **THEN** the MCP server keeps its tools, and the plugin's page and `/health` say that the plugin's tools are missing

### Requirement: Declared tools
The manifest SHALL declare every tool with its description, parameter schema and, optionally, `tier`, `trustedOutput`, `methods`, `persists` and filler lines. Missing values SHALL mean the cautious choice: tier `confirm`, untrusted output, and only `GET` requests. A tool that declares any method other than `GET` SHALL always count as `persists`. A malformed parameter schema and a key that is written twice SHALL be errors of the plugin.

#### Scenario: Malformed parameter schema
- **WHEN** a parameter has the type `text`, which JSON schema does not know
- **THEN** the plugin is rejected with an error naming the line

#### Scenario: Defaults
- **WHEN** a tool declares only a description and parameters
- **THEN** its tier is `confirm`, its output is untrusted, and it can only send `GET` requests

#### Scenario: Writing tool in a tainted run
- **WHEN** a `safe` plugin tool with `methods: [POST]` is called in a run that has read mail
- **THEN** the call is escalated to `confirm`

#### Scenario: Declared tool without code
- **WHEN** the manifest declares a tool that `plugin.js` does not export as a function
- **THEN** the plugin is rejected with an error naming the tool

### Requirement: Plugin namespace
A plugin's tools SHALL use its id as their namespace, so tool `forecast` of plugin `sunshade` is `sunshade.forecast`. A plugin in `/config` SHALL NOT use a reserved namespace or the id of a bundled plugin.

#### Scenario: Reserved id
- **WHEN** a plugin in `/config/plugins/` has the id `mail`
- **THEN** it is rejected because `mail` is reserved

#### Scenario: Bundled id
- **WHEN** a plugin in `/config/plugins/` has the id `proxmox`
- **THEN** it is rejected because a bundled plugin has that id

### Requirement: Declared connections
The manifest SHALL declare each server the plugin talks to as a named connection with its kind of authentication (none, header, basic or query parameter). A connection SHALL either have a fixed `https` URL in the manifest or leave the URL to the user. The manifest SHALL NOT contain secret names.

#### Scenario: URL set by the user
- **WHEN** connection `api` has no URL in the manifest
- **THEN** the plugin needs `connections.api.url` from the user's settings before its tools appear

#### Scenario: Fixed URL cannot be redirected
- **WHEN** the manifest fixes the URL of `api` and the user's settings also set one
- **THEN** the settings are rejected with an error naming the key

### Requirement: User settings
User values SHALL be read from `/config/plugins.yaml` under `plugins.<id>`: `enabled` (default true), per connection `url`, `authSecret`, `username` and `certificateFingerprint`, and `settings` as declared in the manifest with type, description and default. Secrets SHALL be given only by name. Values SHALL be checked against the manifest, and changes SHALL take effect without a restart.

#### Scenario: Missing required value
- **WHEN** an approved plugin lacks a required setting or URL
- **THEN** its tools are not in any tool list and the config view names the missing key

#### Scenario: Wrong type
- **WHEN** a setting declared as a number is set to a word
- **THEN** that plugin is inactive with an error naming the key, and other plugins keep working

#### Scenario: Disabled
- **WHEN** `plugins.sunshade.enabled` is set to `false`
- **THEN** the plugin's tools and skills disappear from the next turn and its approval is kept

#### Scenario: Unresolved secret
- **WHEN** `authSecret` names a secret that no source has
- **THEN** the secrets view flags the name with the plugin's key as its location

### Requirement: Broken settings file
An invalid `plugins.yaml` SHALL fail startup like an invalid `risk.yaml`. On reload, the previous settings SHALL stay active and the error SHALL be shown.

#### Scenario: Broken reload
- **WHEN** `plugins.yaml` is saved with invalid YAML while Marshal runs
- **THEN** plugins keep working with the previous settings and the config view shows the error

### Requirement: Approval before use
A plugin from `/config` SHALL have no effect until an admin approves it, including on first discovery. The approval SHALL cover a fingerprint over the paths and contents of all its files. While a plugin is not approved, none of its tools or skills SHALL be registered and none of its code SHALL run.

#### Scenario: New plugin
- **WHEN** a plugin folder is added
- **THEN** its tools are in no tool list, its script has not run, and the plugin waits for approval

#### Scenario: Any file changes
- **WHEN** one character of an approved plugin's skill file changes
- **THEN** the whole plugin is inactive until an admin approves the new files

#### Scenario: Change undone
- **WHEN** the files of a changed plugin are restored to the approved content
- **THEN** the plugin is active again without a new decision

#### Scenario: Files change during a call
- **WHEN** `plugin.js` changes on disk while a tool call of the plugin runs
- **THEN** the call finishes with the approved code and no later call runs the new code before approval

### Requirement: Waiting plugins are announced
Each newly waiting plugin version SHALL raise the health warning `plugin.pending` and SHALL notify the instance owner once with priority `normal`.

#### Scenario: Update waits
- **WHEN** an approved plugin's files change
- **THEN** `/health` shows `plugin.pending` with the plugin id and the owner gets one notification

### Requirement: Deciding on a plugin
A signed-in admin SHALL be able to approve or reject a plugin, and to withdraw an approval. A decision SHALL name the fingerprint that was reviewed and SHALL fail with 409 and code `plugin.changed` when the files differ from it. A machine token SHALL NOT decide. Every decision SHALL be audited with the user, the plugin id and the fingerprint.

#### Scenario: Files changed during review
- **WHEN** a plugin's files change after an admin opened it and before they approve
- **THEN** the response is 409 with code `plugin.changed` and nothing is approved

#### Scenario: Token
- **WHEN** a machine token with the `admin` scope sends an approval
- **THEN** the response is 403

#### Scenario: Read-only configuration
- **WHEN** `/config` is mounted read-only and an admin approves a plugin
- **THEN** the plugin becomes active from the next turn

#### Scenario: Rejected
- **WHEN** an admin rejects a plugin
- **THEN** it stays inactive and is offered again only when its files change

#### Scenario: Withdrawn
- **WHEN** an admin withdraws the approval of an active plugin
- **THEN** its tools and skills disappear from the next turn

### Requirement: Approval screen
Before a decision, the web UI SHALL show in plain language what the plugin may do: every tool with tier, trust of its output and allowed methods, every connection with its effective URL and secret name, and its skills. It SHALL show all files as text, and for an update the differences from the approved files. Plugin text SHALL never be rendered as HTML.

#### Scenario: Update asks for more
- **WHEN** an update lowers a tool's tier from `confirm` to `safe` and adds a connection
- **THEN** both changes are marked in the permission summary, apart from the file differences

#### Scenario: Markup in a description
- **WHEN** a tool description contains HTML
- **THEN** the screen shows the markup as text

### Requirement: Bundled plugins
Marshal SHALL be able to ship plugins as part of the application. A bundled plugin SHALL be active without approval, MAY use a reserved namespace, SHALL run in the same sandbox as any other plugin, and SHALL be listed as bundled. Files under `/config` SHALL NOT be able to change a bundled plugin.

#### Scenario: Proxmox without new steps
- **WHEN** an instance with a `proxmox` section in `marshal.yaml` is upgraded
- **THEN** the same `infra.*` tools are available without an approval or a change to its configuration

#### Scenario: Settings in the wrong file
- **WHEN** `plugins.yaml` contains settings for `proxmox`
- **THEN** they are rejected with an error that points to the `proxmox` section of `marshal.yaml`

### Requirement: Plugin API
Admins SHALL be able to list plugins with state, permissions and errors, and to read a plugin's current and approved files, through `/api/v1/config/plugins`. Responses SHALL contain secret names but never secret values.

#### Scenario: Non-admin
- **WHEN** a user without `admin` lists plugins
- **THEN** the response is 403

#### Scenario: State shown
- **WHEN** an admin lists plugins and one lacks a required setting
- **THEN** that plugin's entry says it is approved, inactive, and which key is missing

### Requirement: Plugin validation command
`marshal plugins validate <dir>` SHALL check a plugin folder with the same checks as loading, print every error with file and position or a summary of the plugin's permissions, and exit with code 0 when it is valid and 1 otherwise. It SHALL need no database, configuration or network, and SHALL NOT run the plugin's code.

#### Scenario: Valid
- **WHEN** the command runs on a valid plugin
- **THEN** it prints tools with tiers, connections and skills, and exits with code 0

#### Scenario: Several errors
- **WHEN** the manifest has an unknown key and the script has a syntax error
- **THEN** both errors are printed with their positions and the exit code is 1

### Requirement: No agent access to plugins
No model-facing tool SHALL create, change, approve, enable or configure a plugin.

#### Scenario: Tool list
- **WHEN** the tool list for any run is built
- **THEN** it contains no tool that manages plugins
