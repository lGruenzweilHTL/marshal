# Spec Delta

## ADDED Requirements

### Requirement: Tools that act
A discovered MCP tool SHALL count as acting on devices unless the server annotates it as read-only and the server is not configured `untrusted: true`. A tool without the annotation SHALL count as acting.

#### Scenario: State lookup after reading mail
- **WHEN** a run that read mail calls a tool the server annotates as read-only
- **THEN** taint does not require confirmation for it

#### Scenario: Missing annotation
- **WHEN** a server reports a tool without a read-only annotation
- **THEN** the tool counts as acting

#### Scenario: Untrusted server claims read-only
- **WHEN** a server with `untrusted: true` annotates a tool as read-only
- **THEN** the tool still counts as acting
