# Spec Delta

## MODIFIED Requirements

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
