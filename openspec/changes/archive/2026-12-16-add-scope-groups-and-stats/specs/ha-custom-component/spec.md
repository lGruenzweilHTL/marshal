# Spec Delta

## ADDED Requirements

### Requirement: Stats sensors
The integration SHALL provide sensors for the values of the stats sections `cost`, `attention` and `tasks`, refreshed about once a minute with one request. It SHALL create only the entities whose section the token may read. Numeric sensors SHALL support Home Assistant's long-term statistics where the value allows it. The kill switch and health problems SHALL be binary sensors.

#### Scenario: Token with all stats scopes
- **WHEN** the entry's token was created from the `home-assistant` preset
- **THEN** the Marshal device has entities for all three sections

#### Scenario: Section switched off
- **WHEN** the token lacks `stats:cost`
- **THEN** no cost entities exist, and the other sensors work

#### Scenario: Marshal unreachable
- **WHEN** Marshal cannot be reached
- **THEN** the sensors become unavailable and recover on their own, and turns still answer with the short spoken error

### Requirement: Works without stats
The conversation agent and the AI Task entity SHALL work when the token has no `stats:` scope and when Marshal does not offer the stats endpoints. Missing stats SHALL NOT start a reauthentication.

#### Scenario: Token from before the update
- **WHEN** the integration is updated and its token has only `conversation:write`
- **THEN** the conversation agent works, no sensors or calendar exist, and no error is shown

#### Scenario: Older Marshal
- **WHEN** Marshal answers the stats request with 404
- **THEN** the integration loads without sensors or calendar

### Requirement: Currency of costs
The cost sensors SHALL have no unit by default, because Marshal reports costs without a currency. The user SHALL be able to choose a currency in the integration's options, and the cost sensors SHALL then be monetary sensors in it.

#### Scenario: Currency chosen
- **WHEN** the user sets the currency to `EUR`
- **THEN** the cost sensors show their values in EUR, without converting them

### Requirement: Schedule calendar
When the token has `stats:schedule`, the integration SHALL provide a read-only calendar with the runs of Marshal's scheduled tasks. Each run SHALL be an event titled with the task's name, or with a generic translated title when it has none. The calendar SHALL NOT offer creating, changing or deleting events.

#### Scenario: Month view
- **WHEN** the user opens the calendar for a month in which the briefing runs daily
- **THEN** every upcoming run of that month is shown at its time

#### Scenario: Unnamed task
- **WHEN** a scheduled task has no name
- **THEN** its event has the generic title

### Requirement: Reauthentication for turns
When Marshal rejects the token of a turn or a stats request with 401, or a turn with 403, the integration SHALL start Home Assistant's reauthentication flow in addition to the spoken error. The flow SHALL accept a token that carries `conversation:write`, and SHALL require `aitasks:write` only when a rejected AI task started it.

#### Scenario: Token revoked
- **WHEN** the token was revoked and the user speaks a turn
- **THEN** the satellite says that access was refused, and Home Assistant asks for a new token

#### Scenario: Token without AI tasks
- **WHEN** a rejected turn started the flow and the user enters a token with only `conversation:write`
- **THEN** the entry is updated and the conversation agent works

### Requirement: Reconfiguration
The user SHALL be able to change Marshal's address and token in the integration's settings without removing it. The new values SHALL pass the same checks as the initial setup, and entity ids SHALL stay the same.

#### Scenario: Marshal moved
- **WHEN** the user changes the address to a reachable Marshal
- **THEN** the entry uses the new address and the assistant pipeline keeps its conversation agent

#### Scenario: Wrong address
- **WHEN** the new address is not reachable
- **THEN** the form shows the error and the old address stays in use

### Requirement: Diagnostics
The integration SHALL offer downloadable diagnostics with Marshal's version, the supported API versions, the token's scopes and the latest stats. The token SHALL be redacted, as SHALL the address.

#### Scenario: Download
- **WHEN** the user downloads the diagnostics
- **THEN** the file contains the scopes and neither the token nor Marshal's address
