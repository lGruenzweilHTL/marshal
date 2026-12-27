# config-editing Specification

## Purpose

Lets admins edit the files under `/config` from the web UI and the admin API while those files stay the only source
of truth for what Marshal runs with.

## Requirements

### Requirement: Files are the source of truth
Every edit SHALL be written to the file under `/config` and take effect only through the same loading and reload path
as an edit made outside Marshal. The system SHALL NOT store configuration in the database or keep a second copy that
can differ from the files.

#### Scenario: UI edit reaches the file
- **WHEN** an admin changes a risk rule's tier in the web UI and saves
- **THEN** `risk.yaml` on disk contains the new tier and the rule takes effect through the reload of that file

#### Scenario: Outside edit shows in the UI
- **WHEN** `satellites.yaml` is changed with a text editor on the host
- **THEN** the next read of the file through the API returns the new content

### Requirement: Editable files
The editable files SHALL be `marshal.yaml`, `risk.yaml`, `satellites.yaml`, `plugins.yaml`, `mcp/*.yaml`, `skills/<name>/SKILL.md`
and other files in a skill folder, and `templates/*.md`. Any other path, including `tasks/` and `plugins/`, SHALL be refused.

#### Scenario: Task example refused
- **WHEN** an admin tries to save `tasks/briefing.yaml`
- **THEN** the response is 404 and the file is unchanged

#### Scenario: Plugin settings
- **WHEN** an admin saves valid settings for an approved plugin in `plugins.yaml`
- **THEN** the file holds them and the plugin uses them from the next call

#### Scenario: Plugin code refused
- **WHEN** an admin tries to save `plugins/sunshade/plugin.js` through the config API
- **THEN** the response is 404 and the file is unchanged

### Requirement: Paths stay inside /config
A file path SHALL be resolved relative to `/config` and SHALL be refused when it is absolute, contains `..`, or
resolves (including through symbolic links) outside its editable directory.

#### Scenario: Traversal refused
- **WHEN** an admin saves `skills/../../data/marshal.db`
- **THEN** the request is refused with 400 and nothing is written

### Requirement: Admin only
Every config editing endpoint SHALL require the `admin` scope, and the editor SHALL be shown only to users with the
`admin` role. No model-facing tool SHALL read or change configuration files.

#### Scenario: Non-admin save
- **WHEN** a user without `admin` saves a config file
- **THEN** the response is 403 and the file is unchanged

#### Scenario: No agent tool
- **WHEN** the tool list for any run is built
- **THEN** it contains no tool that edits files under `/config`

### Requirement: Writable configuration
Editing SHALL be available only when `/config` is writable by the Marshal process. When it is not, every write
endpoint SHALL respond with 409 and code `config.read_only`, and the view SHALL stay read-only and explain that the
directory is mounted read-only.

#### Scenario: Read-only mount
- **WHEN** `/config` is mounted read-only and an admin saves `risk.yaml`
- **THEN** the response is 409 with code `config.read_only` and the view shows the files as read-only

### Requirement: No editing in demo mode
When demo mode is on, every write endpoint SHALL respond with 409 and code `config.demo`, and the view SHALL stay
read-only.

#### Scenario: Demo instance
- **WHEN** demo mode is on and an admin saves `satellites.yaml`
- **THEN** the response is 409 with code `config.demo` and the file is unchanged

### Requirement: Optimistic concurrency
Each file read SHALL return a version derived from the file's content. A save SHALL carry the version it was based on
and SHALL fail with 409 and code `config.conflict` when the file on disk no longer has that version.

#### Scenario: Changed on disk
- **WHEN** an admin opens `risk.yaml`, the file is then changed on the host, and the admin saves
- **THEN** the response is 409 with code `config.conflict` and the host's change is kept

#### Scenario: New file exists already
- **WHEN** an admin creates `mcp/paperless.yaml` and that file already exists
- **THEN** the response is 409 with code `config.conflict`

### Requirement: Validation before writing
Before writing, the system SHALL check the new content with the same checks the reload of that file runs: the literal
secret check, parsing and validation. When any check fails, the response SHALL be 422 listing every error with key
path and line where known and without values, and the file SHALL stay unchanged.

#### Scenario: Literal secret refused
- **WHEN** an admin saves `marshal.yaml` with `apiKey: abc` under a model
- **THEN** the response is 422 naming the key path without the value, and the file is unchanged

#### Scenario: Invalid rule refused
- **WHEN** an admin saves a risk rule with tier `maybe`
- **THEN** the response is 422 naming the rule's key path and the file is unchanged

### Requirement: Dry run
The API SHALL offer a validation-only call that runs the same checks on given content and writes nothing.

#### Scenario: Validate while typing
- **WHEN** the raw editor sends invalid YAML to the validation call
- **THEN** the response lists the error with line and column and the file is unchanged

### Requirement: Atomic writes
A save SHALL replace the file atomically, so the watcher and other readers see either the old or the new content,
never a partial file.

#### Scenario: Reader during save
- **WHEN** the file is read while a save of it is in progress
- **THEN** the content read is either the complete old content or the complete new content

### Requirement: In-place changes keep the file's text
A form edit SHALL change only the text of the values it changes, adds or removes. Comments, blank lines, key order,
quoting style and all other values SHALL stay unchanged. An added key SHALL go at the end of its mapping with the
mapping's indentation.

#### Scenario: Comments kept
- **WHEN** an admin changes `instance.timeZone` in a `marshal.yaml` with comments above and beside it
- **THEN** the saved file differs from the old one only in that value

#### Scenario: Unchanged form
- **WHEN** an admin saves a form without changing anything
- **THEN** the file is byte-for-byte unchanged

#### Scenario: Added key
- **WHEN** an admin adds a satellite profile in the form
- **THEN** the new profile is appended to the `satellites` mapping with its indentation and the rest of the file is unchanged

### Requirement: Raw editing
Every editable file SHALL also be editable as text. A raw save SHALL go through the same concurrency, validation,
atomic write, history and audit as a form save.

#### Scenario: Raw save of a skill
- **WHEN** an admin edits the body of `skills/house-status/SKILL.md` in the raw editor and saves
- **THEN** the file holds the new text and the skill catalog reloads it

### Requirement: Forms for structured files
The web UI SHALL offer forms for `risk.yaml`, `satellites.yaml`, `mcp/*.yaml`, the sections of `marshal.yaml` and the
frontmatter of skills and templates. Content a form cannot show SHALL be kept unchanged, and the form SHALL offer the
raw editor for it.

#### Scenario: Unknown construct
- **WHEN** a form opens a file section the form cannot represent
- **THEN** the form marks that section as raw-only, links to the raw editor, and saving the form leaves that section unchanged

### Requirement: Value sources
For `marshal.yaml`, the editor SHALL show for each value whether it comes from the built-in default, `marshal.yaml`
or an environment variable (naming the variable). A value set by an environment variable SHALL NOT be editable in the
form.

#### Scenario: Environment override
- **WHEN** `MARSHAL__Http__PathBase` is set and an admin opens the HTTP section
- **THEN** `pathBase` shows the variable name as its source and cannot be edited in the form

### Requirement: Restart pending
After a saved change to a setting that needs a restart, the editor SHALL show that a restart is pending and which
keys differ between the file and the running configuration, until the process restarts.

#### Scenario: Model change
- **WHEN** an admin changes a model's `model` value and saves
- **THEN** the editor shows "restart pending" with that key until Marshal restarts

### Requirement: Secret name fields
A field whose key ends in `Secret` SHALL accept only a secret name and SHALL offer the instance secret names known to
the secret store. Creating a new secret from such a field SHALL store the value through the secret store and write
only the name to the file.

#### Scenario: New secret from a form
- **WHEN** an admin enters a new secret for `freshrss.apiPasswordSecret` in the form
- **THEN** the value is stored as an instance database secret, the file contains only the name, and no response contains the value

### Requirement: Creating and deleting files
Admins SHALL be able to create and delete MCP server files, skills (a folder with `SKILL.md`) and templates. Names
SHALL follow the naming rules of their file kind. A new file SHALL be validated like a save. A deletion SHALL need the
current version and SHALL keep a history copy.

#### Scenario: New template
- **WHEN** an admin creates template `garden` with valid frontmatter
- **THEN** `templates/garden.md` exists and the template catalog lists it

#### Scenario: Delete a skill
- **WHEN** an admin deletes skill `rss-digest` with the current version
- **THEN** the folder is removed, a history copy exists, and the skill is no longer offered

### Requirement: History and restore
Before every write or deletion the previous content SHALL be copied to `/data/config-history`. Admins SHALL be able
to list the copies of a file and restore one; a restore SHALL be a save of that content.

#### Scenario: Undo a change
- **WHEN** an admin restores the previous copy of `risk.yaml`
- **THEN** the file holds that content again and the change is audited as a restore

#### Scenario: History pruned
- **WHEN** a file has more history copies than the configured limit
- **THEN** the oldest copies are deleted

### Requirement: Audit
Every save, creation, deletion and restore SHALL be audited with the admin as actor, the file path and a line diff.
Values entered for new secrets SHALL NOT appear in the audit.

#### Scenario: Save audited
- **WHEN** an admin saves `satellites.yaml`
- **THEN** the audit log has an entry with the admin, the path and the diff

### Requirement: Navigation in the configuration
Section links of the configuration view SHALL scroll to their section on the same page, under any base path. On phones the editor SHALL offer the file list in a compact control so the file's content is on the first screen.

#### Scenario: Section link
- **WHEN** the user chooses "MCP servers" in the section list
- **THEN** the page scrolls to that section and the route stays the configuration view
