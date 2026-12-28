## ADDED Requirements

### Requirement: Chat keeps the user's place
The newest message and an open confirmation question SHALL NOT be covered by the confirm bar, the composer or the tab bar. While a reply streams, the chat SHALL follow it only when the user is at the end.

#### Scenario: Question visible
- **WHEN** the user opens a conversation that waits for a confirmation, on a phone or a desktop
- **THEN** the question's text is fully visible above the confirm bar

#### Scenario: Reading back
- **WHEN** the user scrolls up while a reply streams
- **THEN** the position does not change

### Requirement: Control over a reply
The chat SHALL offer Stop while a reply streams and Copy on finished replies. Leaving the view SHALL NOT abort the reply. After a first turn that was stopped or failed, the next message SHALL continue the same conversation when the server created one.

#### Scenario: Leave and return
- **WHEN** the user opens another page while a reply streams and comes back
- **THEN** the reply went on and is shown

#### Scenario: Stop
- **WHEN** the user stops a reply
- **THEN** the text so far stays and the user can send the next message

### Requirement: Drafts
Unsent text SHALL survive navigation within the web UI, per conversation. On touch devices Enter SHALL add a line; elsewhere Enter SHALL send and Shift+Enter SHALL add a line.

#### Scenario: Draft kept
- **WHEN** the user types a message, opens Tasks and returns to the chat
- **THEN** the text is still in the composer
