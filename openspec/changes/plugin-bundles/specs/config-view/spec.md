# Spec Delta

## MODIFIED Requirements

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
