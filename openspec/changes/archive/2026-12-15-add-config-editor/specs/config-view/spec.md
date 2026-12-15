# Spec Delta

## MODIFIED Requirements

### Requirement: Read-only config view
The web UI SHALL show the loaded skills, templates, MCP servers (with status and tool count), risk rules, models (without secrets) and satellite profiles, plus the last reload error per file. The view itself SHALL NOT edit files; its only own write action SHALL be deciding MCP tool approvals. The view SHALL be listed under Settings and reachable from the system view, and SHALL be shown only to users with the `admin` role. Access to the config API SHALL require the `admin` scope.

#### Scenario: Failed reload visible
- **WHEN** the last reload of `risk.yaml` failed
- **THEN** the config view shows the error and that the previous rules are active

#### Scenario: Non-admin
- **WHEN** a user without `admin` opens the config API
- **THEN** the response is 403

#### Scenario: Hidden for non-admins
- **WHEN** a user without the `admin` role opens the system view
- **THEN** no link to the configuration view is shown

## ADDED Requirements

### Requirement: Links to the config editor
When editing is available (see `config-editing`), the config view SHALL link each editable file to the config editor. When it is not, the view SHALL show no edit links and SHALL say why: a read-only `/config` mount or demo mode.

#### Scenario: Edit link
- **WHEN** `/config` is writable, demo mode is off and an admin opens the config view
- **THEN** each editable file has a link to the config editor

#### Scenario: No edit link on a read-only mount
- **WHEN** `/config` is mounted read-only
- **THEN** the config view shows no edit links and says that the configuration is mounted read-only
