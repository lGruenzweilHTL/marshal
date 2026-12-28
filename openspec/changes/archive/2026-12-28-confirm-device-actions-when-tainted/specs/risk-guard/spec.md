# Spec Delta

## MODIFIED Requirements

### Requirement: Taint escalation
A run SHALL become tainted when the result of a tool with `untrustedOutput` enters its context, and SHALL record the taint sources (kind and first tainting step). Taint SHALL never be cleared within a run. In a tainted run, calls to tools flagged `persists` SHALL be escalated from `safe` to `confirm`. Calls to tools that act on devices SHALL be escalated the same way when the run has a taint source other than `event`. Printer pause and emergency stop are exempt: they SHALL run at once, also in tainted runs. The guard SHALL only raise tiers, never lower them, and no risk rule SHALL undo an escalation.

#### Scenario: Reminder after reading mail
- **WHEN** a run reads a mail and then calls a `persists` tool that is `safe` by default
- **THEN** the call becomes a pending action with reason `taint`

#### Scenario: Untainted run
- **WHEN** a run has read no untrusted content and calls the same tool
- **THEN** it executes without confirmation

#### Scenario: Switching after reading mail
- **WHEN** a run reads a mail and then switches a light that a risk rule marks `safe`
- **THEN** the call becomes a pending action with reason `taint`

#### Scenario: Emergency stop after reading mail
- **WHEN** a run reads a mail and then pauses a print or triggers the printer's emergency stop
- **THEN** it executes at once without confirmation

#### Scenario: Ordinary voice command
- **WHEN** a run that read no untrusted content switches the same light
- **THEN** it executes without confirmation

#### Scenario: Event automation
- **WHEN** a task run started by a Home Assistant state change, which read nothing else untrusted, switches a light
- **THEN** it executes without confirmation

#### Scenario: Event automation that reads mail
- **WHEN** such a run reads a mail before switching the light
- **THEN** the call needs approval with reason `taint`
