## ADDED Requirements

### Requirement: Failed seeding
A failure or timeout while demo data is seeded SHALL NOT stop Marshal. Demo data that needs the embedding model SHALL be seeded on a later start when the model was not available.

#### Scenario: Embedding server does not answer
- **WHEN** the embedding server times out during the first start
- **THEN** Marshal keeps running, and the next start with a working server adds the missing memories
