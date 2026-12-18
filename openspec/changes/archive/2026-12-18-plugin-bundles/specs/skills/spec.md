# Spec Delta

## MODIFIED Requirements

### Requirement: Skill format
Skills SHALL be directories under `/config/skills/<name>/`, or under `skills/<name>/` of an active plugin, containing `SKILL.md` with Anthropic Agent Skills frontmatter (`name`, `description`) and optional additional files. Skills SHALL be hot-reloaded. Invalid skills SHALL be rejected individually with an error.

#### Scenario: Invalid frontmatter
- **WHEN** a `SKILL.md` has no `description`
- **THEN** that skill is skipped with an error and other skills load

#### Scenario: Skill from a plugin
- **WHEN** plugin `sunshade` is approved and active and ships the skill `shade-advice`
- **THEN** `shade-advice` is in the skill index, and it disappears when the plugin becomes inactive

#### Scenario: Same name
- **WHEN** a plugin ships a skill with the name of a skill in `/config/skills/`
- **THEN** the skill in `/config/skills/` is used and the plugin's skill is skipped with an error
