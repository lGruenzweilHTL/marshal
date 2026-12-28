## ADDED Requirements

### Requirement: Background model failures
A failure or timeout of the model or an integration while a detector runs, a suggestion is worded or a skill is drafted SHALL be logged and SHALL NOT stop Marshal. Only Marshal's own shutdown SHALL end this work.

#### Scenario: Model timeout while wording
- **WHEN** the model call for a suggestion's text times out
- **THEN** the failure is logged, Marshal keeps running and the other detectors still run
