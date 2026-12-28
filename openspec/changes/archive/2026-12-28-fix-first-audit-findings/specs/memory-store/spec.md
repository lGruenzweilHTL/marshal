## ADDED Requirements

### Requirement: Reopening a closed chunk
A chunk is left open by a write when its resulting `validTo` is empty or in the future. A write that leaves a chunk open SHALL remove the `supersedes` edges pointing at it, whether or not the chunk was closed before, also when nothing else changes. A write without a `validTo` to a chunk that is closed or superseded SHALL NOT keep the old `validTo`. Adding a `supersedes` edge SHALL remove the edge in the opposite direction.

#### Scenario: Moved back
- **WHEN** a chunk was moved to a project and is then moved back with the same content
- **THEN** the general chunk is open, has no incoming `supersedes` edge, and the project chunk is closed

#### Scenario: Superseded title written again
- **WHEN** a chunk that was merged into another is written again
- **THEN** it is open and retrieval returns it, not its former successor

#### Scenario: Superseded title written again with a future end
- **WHEN** a chunk that was superseded and closed is written again with a `validTo` in the future
- **THEN** retrieval returns it, not its former successor

#### Scenario: Superseded before its end
- **WHEN** a chunk with a future `validTo` was superseded and is then written again without an end
- **THEN** its `validTo` is empty and retrieval returns it, not its former successor
