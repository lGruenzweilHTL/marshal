# Spec Delta

## ADDED Requirements

### Requirement: Live topics for tokens
Browser sessions MAY subscribe to every live topic. A machine token SHALL need a scope that allows the topic: `stats:cost` for `runs`, `tasks:read` for `tasks`, `stats:tasks` for `health`. `admin` SHALL allow every topic, and every other topic SHALL require it. A request naming a topic the token may not read SHALL be rejected with 403 as a whole.

#### Scenario: Token without the topic's scope
- **WHEN** a token with only `hooks:uptime-kuma` requests `topics=notifications`
- **THEN** the response is 403 naming the topic, and no event is delivered

#### Scenario: One of two topics not allowed
- **WHEN** a token with `tasks:read` requests `topics=tasks,conversations`
- **THEN** the response is 403 naming `conversations`

#### Scenario: New topic without a scope
- **WHEN** a feature adds a topic without assigning a scope
- **THEN** only browser sessions and `admin` tokens can subscribe to it
