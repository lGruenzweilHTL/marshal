## MODIFIED Requirements

### Requirement: Changing settings
Running the setup in an existing install SHALL use the current values as defaults, back up `compose.yaml` and `config/`, and write only what changed: a key of an existing file is changed or removed only when the answer behind it changed. It SHALL keep comments and other edits. A `compose.yaml` the operator edited SHALL NOT be overwritten; the setup SHALL write its version next to it and say what differs. The setup SHALL NOT report success for answers it did not apply.

#### Scenario: One setting changed
- **WHEN** the operator runs the installer again and changes only the standard model
- **THEN** only that model changes in `config/marshal.yaml`

#### Scenario: Edited compose file
- **WHEN** the operator had added a service to `compose.yaml`
- **THEN** the file is unchanged, and the new version is in `compose.yaml.new`

#### Scenario: Hand-written token name
- **WHEN** `config/mcp/search.yaml` names `authTokenSecret: search_token` and the operator reruns the setup or updates without changing that server
- **THEN** the file is unchanged
