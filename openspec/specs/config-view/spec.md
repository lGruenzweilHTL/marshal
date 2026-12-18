# config-view Specification

## Purpose
A read-only web view of the effective configuration, so the user can see what Marshal runs with without seeing secrets.
## Requirements
### Requirement: Read-only config view
The web UI SHALL show the loaded skills, templates, MCP servers (with status and tool count), risk rules, models (without secrets) and satellite profiles, plus the last reload error per file. The view itself SHALL NOT edit files; its only own write action SHALL be deciding MCP tool and plugin approvals. The view SHALL be listed under Settings and reachable from the system view, and SHALL be shown only to users with the `admin` role. Access to the config API SHALL require the `admin` scope.

#### Scenario: Failed reload visible
- **WHEN** the last reload of `risk.yaml` failed
- **THEN** the config view shows the error and that the previous rules are active

#### Scenario: Non-admin
- **WHEN** a user without `admin` opens the config API
- **THEN** the response is 403

#### Scenario: Hidden for non-admins
- **WHEN** a user without the `admin` role opens the system view
- **THEN** no link to the configuration view is shown

#### Scenario: Waiting plugin
- **WHEN** a plugin waits for approval and an admin opens the config view
- **THEN** the view lists every plugin with its state and tool count, and the waiting one links to its approval screen

### Requirement: MCP tool approvals
For each MCP server, the config view SHALL list tools waiting for approval with the change kind (`new` | `changed`) and, for changed tools, the previous and current description and schemas side by side with the differences marked. An admin SHALL approve or reject each tool. Approving SHALL make the current version trusted; rejecting SHALL keep the tool hidden until its fingerprint changes again. Both SHALL be audited with the user as actor.

#### Scenario: Approve a changed description
- **WHEN** an admin approves `paperless.search` after reviewing the changed description
- **THEN** the tool is visible from the next turn and the audit log has an entry with the admin as actor

#### Scenario: Reject
- **WHEN** an admin rejects a new tool
- **THEN** the tool stays hidden, and it is offered for approval again only when its fingerprint changes

### Requirement: Links to the config editor
When editing is available (see `config-editing`), the config view SHALL link each editable file to the config editor. When it is not, the view SHALL show no edit links and SHALL say why: a read-only `/config` mount or demo mode.

#### Scenario: Edit link
- **WHEN** `/config` is writable, demo mode is off and an admin opens the config view
- **THEN** each editable file has a link to the config editor

#### Scenario: No edit link on a read-only mount
- **WHEN** `/config` is mounted read-only
- **THEN** the config view shows no edit links and says that the configuration is mounted read-only
