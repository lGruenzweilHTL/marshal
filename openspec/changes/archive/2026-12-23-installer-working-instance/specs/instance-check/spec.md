# instance-check Specification

## Purpose

Tells an operator whether a running Marshal can really reach and use everything it is configured for.

## ADDED Requirements

### Requirement: Check command
`marshal check` SHALL test, from the Marshal container, every configured model with one short reply, the embedding model with one embedding, the Home Assistant connection and its MCP server, and every configured service. It SHALL print one line per check with the result and, for a failure, how to fix it. It SHALL NOT print secret values. It SHALL exit with 0 when every check passed and with 2 when one failed.

#### Scenario: Model missing
- **WHEN** the configured Ollama model is not downloaded
- **THEN** the check fails, names the model, prints the download command and exits with 2

#### Scenario: Nothing optional configured
- **WHEN** neither Home Assistant nor a service is configured
- **THEN** only the models are checked
