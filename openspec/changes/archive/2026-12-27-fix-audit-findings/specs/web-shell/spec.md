## MODIFIED Requirements

### Requirement: Health banner
Every page of the web UI SHALL show a banner while health warnings exist, with the highest severity's color, the number of warnings, the first warning's message and a link to the system view (and, for admins, the warning's own link). The user SHALL be able to dismiss the banner; it SHALL reappear when the set of warning codes changes, also when a dismissed warning was resolved and comes back. On phones it SHALL take one line. The banner SHALL update from the `health` live topic.

#### Scenario: Banner on a pending approval
- **WHEN** an MCP tool waits for approval and an admin opens the chat
- **THEN** the chat page shows a banner linking to the configuration view

#### Scenario: Dismissed until changed
- **WHEN** the user dismisses the banner and later a second warning appears
- **THEN** the banner shows again

#### Scenario: Problem comes back
- **WHEN** the user dismisses a warning, it is resolved, and the same warning appears again
- **THEN** the banner is shown again

## ADDED Requirements

### Requirement: Unsaved changes are protected
Views with a form that holds unsaved changes (config editor, chunk editor, preferences) SHALL ask before in-app navigation and before the tab closes; cancelling SHALL keep the user on the page with the changes. An action on the same page SHALL NOT discard unsaved input, and a failed save SHALL keep what the user typed, secret values included.

#### Scenario: Cancel keeps the page
- **WHEN** the user edits a file, follows any link and cancels the question
- **THEN** the page and the edits are unchanged

#### Scenario: Pin while editing
- **WHEN** the user toggles Pin with an unsaved edit of the chunk's content
- **THEN** the edit is still there

### Requirement: Scroll position
A new page SHALL open at its top, going back SHALL restore the previous position, and the page behind an open dialog SHALL NOT scroll. Live updates SHALL keep the pages of a list the user already loaded.

#### Scenario: Back to a list
- **WHEN** the user opens an item far down in a list and goes back
- **THEN** the list is at the earlier position

### Requirement: Stale antiforgery token
When a request fails because its antiforgery token no longer matches the session, the web UI SHALL fetch a new token and repeat the request once.

#### Scenario: Signed in again in another tab
- **WHEN** the user signed out and in again in another tab and then saves in this one
- **THEN** the save succeeds without a reload
