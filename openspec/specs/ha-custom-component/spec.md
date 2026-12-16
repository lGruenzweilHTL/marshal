# ha-custom-component Specification

## Purpose
The Home Assistant custom integration that makes Marshal a conversation agent for Assist: setup, field mapping, streaming and follow-ups.

## Requirements

### Requirement: Config flow with version check
The integration SHALL be set up through a config flow asking for the Marshal base URL and an API token. The flow SHALL call `GET /api/versions` and SHALL fail with a clear, translated error when the API version the component targets (v1) is not supported, when Marshal is unreachable, or when the token is rejected.

#### Scenario: Supported version
- **WHEN** `/api/versions` lists `1.0` and the token is valid
- **THEN** the config entry is created

#### Scenario: Unsupported version
- **WHEN** `/api/versions` does not list `1.0`
- **THEN** the flow shows the error "Marshal does not support this integration's API version" and no entry is created

#### Scenario: Invalid token
- **WHEN** a test call with the token returns 401 or 403
- **THEN** the flow shows an authentication error

### Requirement: Conversation agent
The integration SHALL register a conversation entity that supports German and English and forwards every turn to `POST /api/v1/conversation/turns`. It SHALL NOT send entity states or other HA data beyond the turn fields.

#### Scenario: Turn forwarded
- **WHEN** Assist delivers "wie weit ist der Druck?" in German from a satellite
- **THEN** Marshal receives one request with `text`, `language = de`, `conversationId`, `deviceId`, `satelliteId`, `areaId`, `haUserId` and `inputMode`

### Requirement: Field mapping
The component SHALL map HA's snake_case fields to Marshal's camelCase JSON: `conversation_id` → `conversationId`, `device_id` → `deviceId`, `satellite_id` → `satelliteId`, the device's area → `areaId`, the context user → `haUserId`. It SHALL generate a conversation id when HA provides none and return it to HA.

#### Scenario: Area from device registry
- **WHEN** the turn's device is assigned to area `kitchen`
- **THEN** the request carries `areaId = kitchen`

#### Scenario: No conversation id
- **WHEN** HA provides no conversation id
- **THEN** the component generates one, sends it, and returns it as the result's conversation id

### Requirement: Input mode
The component SHALL set `inputMode = voice` when the turn came through speech-to-text (satellite or app microphone) and `inputMode = text` when it was typed.

#### Scenario: Typed in the Assist dialog
- **WHEN** a user types a message in the HA app's Assist dialog
- **THEN** the request carries `inputMode = text`

#### Scenario: Spoken on a satellite
- **WHEN** a turn comes from an Assist satellite pipeline run with STT
- **THEN** the request carries `inputMode = voice`

### Requirement: Streaming into HA
The component SHALL read Marshal's SSE stream and pass `delta` events to HA's chat log as streamed assistant content, so HA can start TTS before the reply is complete. `status` events SHALL NOT be spoken. The final event SHALL set the response speech and `continue_conversation`.

#### Scenario: Deltas streamed
- **WHEN** Marshal sends three `delta` events and a final event
- **THEN** HA receives the three chunks in order and the final speech equals their concatenation or the final `speech`

#### Scenario: Continue conversation
- **WHEN** the final event has `continueConversation = true`
- **THEN** the conversation result has `continue_conversation = True`

### Requirement: Follow-up reference
When HA passes an `extra_system_prompt` containing `marshal-followup:<nonce>`, the component SHALL send `followupRef = <nonce>` with the turn and SHALL NOT forward the rest of the extra system prompt.

#### Scenario: Follow-up turn
- **WHEN** the reply to a `start_conversation` announcement arrives with `extra_system_prompt = "marshal-followup:abc123"`
- **THEN** the request carries `followupRef = abc123`

#### Scenario: Other extra prompt
- **WHEN** the extra system prompt contains no `marshal-followup:` marker
- **THEN** `followupRef` is null

### Requirement: Errors are spoken briefly
When Marshal is unreachable, times out or returns an error, the component SHALL return a short spoken error in the turn's language and SHALL NOT raise.

#### Scenario: Marshal down
- **WHEN** the connection to Marshal fails
- **THEN** the response speech says Marshal is unreachable, in the turn's language

### Requirement: AI Task entity
The integration SHALL register an `ai_task` entity that supports generating data and attachments, and no image generation. For each task it SHALL send the task name, the instructions, the structure converted to a JSON Schema, HA's configured language and the resolved attachment files to `POST /api/v1/ai-tasks`, and SHALL return Marshal's `data` with the chat log's conversation id. It SHALL NOT send entity states or other HA data beyond the task fields. Errors from Marshal (unreachable, 403, 4xx, 5xx, timeout) SHALL raise a translated Home Assistant error that names the cause; a 403 SHALL say that the token lacks `aitasks:write`.

#### Scenario: Task forwarded
- **WHEN** an automation calls `ai_task.generate_data` on Marshal's entity with instructions, a structure and a camera snapshot
- **THEN** Marshal receives one multipart request with the task JSON, the JSON Schema and the image, and the action's response contains Marshal's data

#### Scenario: Token without scope
- **WHEN** Marshal answers 403
- **THEN** the action fails with an error saying the token needs the `aitasks:write` scope

#### Scenario: Reauth for a new token
- **WHEN** the AI task endpoint answers 403
- **THEN** HA shows a reauthentication flow for the Marshal entry, and entering a valid token with `aitasks:write` updates the entry without removing it

#### Scenario: Structure conversion
- **WHEN** the structure has a required boolean field and an optional text field
- **THEN** the JSON Schema has a boolean property and a string property, and only the first is listed as required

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
