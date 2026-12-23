## ADDED Requirements

### Requirement: Exposed entities only
Marshal SHALL use Home Assistant's MCP address that offers only entities exposed to Assist. When the Home Assistant version has no such address, Marshal SHALL use the main address, treat calls without a recognizable target as unresolved unless the tool only reads, and show a health warning. A config migration SHALL change the main address of existing installs.

#### Scenario: Administrative tools
- **WHEN** Home Assistant offers tools that can perform any action, and the token belongs to an administrator
- **THEN** the model does not see these tools

#### Scenario: Older Home Assistant
- **WHEN** Home Assistant does not know the exposed-only address
- **THEN** home control still works, and a health warning recommends updating Home Assistant

## MODIFIED Requirements

### Requirement: HA target resolver
The system SHALL register an `IRiskTargetResolver` for the `ha` namespace that expands a call's `name`, `area`, `floor`, `domain` and `device_class` arguments to the concrete exposed entities, each with domain and device class. Unknown names or empty results SHALL be reported as unresolved. A call that addresses something in any other form (for example `entity_id`, `device_id`, `area_id`, `target` or an action name) SHALL be reported as unresolved.

#### Scenario: Area expansion
- **WHEN** `ha.intent__HassTurnOff` is called with `area = hall` and the hall has two lights and a lock
- **THEN** the resolver returns all three entities, and a lock rule makes the call `confirm`

#### Scenario: Non-exposed entity
- **WHEN** a call names an entity that is not exposed to Assist
- **THEN** the resolver reports it as unresolved

#### Scenario: Target in an unknown form
- **WHEN** a Home Assistant tool is called with `entity_id = lock.front_door`
- **THEN** the call is `confirm` with reason `unresolved_target`
