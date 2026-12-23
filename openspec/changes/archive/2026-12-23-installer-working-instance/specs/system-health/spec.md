## ADDED Requirements

### Requirement: Model warnings
The health warnings SHALL name every configured model and embedding model whose provider is unreachable, refuses the key or does not have the model. Checking SHALL NOT cause model costs.

#### Scenario: Model not downloaded
- **WHEN** a configured Ollama model is not on the server
- **THEN** the warnings contain code `model.missing` with the model's name

#### Scenario: Provider back
- **WHEN** the provider becomes reachable again
- **THEN** the warning disappears without a restart

### Requirement: Untrusted proxy warning
When a request with forwarded headers arrives from an address that is not trusted, the health warnings and the log SHALL name that address, also when a domain or other trusted proxies are configured.

#### Scenario: Wrong trusted address
- **WHEN** `http.trustedProxies` has `10.0.0.5` and the proxy connects from `172.21.0.1`
- **THEN** the log names `172.21.0.1` and the setting to change
