## ADDED Requirements

### Requirement: Empty sections and entries
In `risk.yaml`, `satellites.yaml` and `mcp/*.yaml`, a list or map key without a value SHALL be read as empty. A list or map entry without a value SHALL be a validation error that names it. Neither SHALL cause an unhandled exception at startup, on reload or on save.

#### Scenario: Last rule removed
- **WHEN** `risk.yaml` contains only `risk:`
- **THEN** it loads with no rules

#### Scenario: Entry without a value
- **WHEN** `satellites.yaml` has an entry `assist_satellite.kitchen:` with no settings
- **THEN** a validation error names that entry
