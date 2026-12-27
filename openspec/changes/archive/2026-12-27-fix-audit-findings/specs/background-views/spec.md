## ADDED Requirements

### Requirement: Live inbox
The Inbox and Home SHALL update from the live stream and after a reconnect when approvals, input requests, proposals, suggestions or notifications change. The Inbox badge SHALL also count open input requests. An approval link whose action is no longer pending SHALL say that it was already decided or has expired.

#### Scenario: Approval arrives
- **WHEN** a background run asks for approval while the Inbox is open
- **THEN** the approval appears without a reload

#### Scenario: Old approval link
- **WHEN** the user opens the link of an expired approval
- **THEN** the page says that the approval was already decided or has expired
