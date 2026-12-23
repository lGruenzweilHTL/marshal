```mermaid
flowchart LR
%% Marshal: runtime connections
%% KEEP UP TO DATE: must match the clients and separate services that talk to Marshal (marshal-ha, web/, MCP endpoint,
%% executor host). Update it in the same change that adds or removes one or changes how it connects (see
%% docs/latest/diagrams/README.md).
    HaComponent["marshal-ha custom component<br/>(Assist conversation agent)"]
    Web["web/ SPA<br/>(served by Marshal.Api)"]
    Companion["HA companion app<br/>(actionable push)"]
    McpClients["External MCP clients<br/>(Claude Code, VS Code)"]
    Api["Marshal.Api"]
    ExecutorHost["Marshal.ExecutorHost<br/>(coding sandbox, own image)"]

    HaComponent -- "plain HTTP :8080 (token, home-assistant scope)" --> Api
    Web -- "HTTPS (:8443 or proxy) + live updates" --> Api
    Companion -- "via HA events (nonce-verified)" --> Api
    McpClients -- "MCP /mcp (mcp:read, mcp:write)" --> Api
    Api -- "HTTP (scoped token)" --> ExecutorHost
    ExecutorHost -- "callbacks (per-task token)" --> Api
```
