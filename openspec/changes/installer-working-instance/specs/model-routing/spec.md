## ADDED Requirements

### Requirement: Output limit
Each configured model MAY have a `maxOutputTokens` setting, and model calls SHALL request it. Without the setting, Anthropic models SHALL get a default that is large enough for long replies and tool calls, and other providers SHALL use their own default. A reply that ends at the limit SHALL be marked as cut off.

#### Scenario: Long Claude reply
- **WHEN** a Claude model without `maxOutputTokens` writes a reply of 3,000 tokens
- **THEN** the reply is complete

### Requirement: Context length reaches the provider
For a provider that lets the client choose the context size (Ollama), model calls SHALL request the configured `contextLength`.

#### Scenario: Ollama
- **WHEN** an Ollama model has `contextLength: 32768`
- **THEN** its calls ask Ollama for a context of 32768 tokens
