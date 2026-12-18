# Spec Delta

## MODIFIED Requirements

### Requirement: Reserved namespaces
The namespaces `agent`, `memory`, `tasks`, `notifications`, `timers`, `mail`, `rss`, `printer`, `calendar`, `notes`, `places`, `energy`, `artifacts`, `infra`, `repos`, `media`, `music`, `system`, `maintenance` and `web` SHALL be reserved for built-in tools and bundled plugins. Built-in namespaces SHALL name capabilities, never providers.

#### Scenario: Reserved namespace used by another tool source
- **WHEN** a non-built-in tool source registers a tool in namespace `mail`
- **THEN** that tool source is rejected with a clear error and all other tools keep working

#### Scenario: Capability namespace for a provider integration
- **WHEN** an MCP server is configured with id `music`
- **THEN** it is rejected because `music` is reserved

#### Scenario: Bundled plugin
- **WHEN** the bundled Proxmox plugin offers its tools in namespace `infra`
- **THEN** they are accepted

### Requirement: Tool descriptors
Each tool SHALL declare its default risk tier, whether its output is untrusted (`untrustedOutput`), and whether it persists state the agent acts on later (`persists`). A built-in tool or a tool of an approved plugin MAY declare a short filler line per supported language (German and English) that is spoken while it runs.

#### Scenario: Descriptor flags are read by the guard
- **WHEN** a tool declared with `untrustedOutput` returns a result
- **THEN** the run is marked tainted (see `risk-guard`)

#### Scenario: Filler line declared
- **WHEN** `printer.snapshot` declares the fillers "Ich schaue mir den Drucker an." and "Let me look at the printer."
- **THEN** a German voice turn that calls it can speak the German line

### Requirement: External tool sources
The registry SHALL accept tools from MCP servers, skills and approved plugins in addition to built-in tools. Each source SHALL register and unregister as a unit on reload.

#### Scenario: Source removed
- **WHEN** an MCP server file is deleted
- **THEN** all its tools disappear from the registry and the rest stay

#### Scenario: Plugin approval withdrawn
- **WHEN** an admin withdraws the approval of a plugin
- **THEN** all its tools disappear from the registry and the rest stay

### Requirement: Fail-closed default for external tools
External tools that no risk rule matches SHALL default to `confirm`. Built-in tools and tools of approved plugins SHALL use their descriptor's default tier.

#### Scenario: Unmatched MCP tool
- **WHEN** a new MCP server's tool matches no rule in `risk.yaml`
- **THEN** calling it creates a pending action with reason `rule`

#### Scenario: Approved plugin tool
- **WHEN** an approved plugin declares a tool as `safe` and no rule in `risk.yaml` matches it
- **THEN** calling it runs without confirmation

#### Scenario: Rule beats the plugin
- **WHEN** `risk.yaml` makes `sunshade.*` `forbidden` and the approved plugin declares its tools as `safe`
- **THEN** the tools are not in the tool list and a call is denied
