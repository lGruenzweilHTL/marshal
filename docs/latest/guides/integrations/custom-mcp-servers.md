---
icon: fa-solid fa-plug-circle-plus
description: "Connect any Model Context Protocol (MCP) server to Marshal so its tools appear next to the built-in ones."
---

# Add a custom MCP server

Connect any Model Context Protocol (MCP) server to Marshal so its tools appear next to the built-in ones.

## Before you start

- An MCP server that speaks streamable HTTP, or a command Marshal can start.
- Access to `/config/mcp/`.
- For authentication: a secret holding the token, see [secrets](../secrets.md).

> [!IMPORTANT]
> The Marshal container has no Node.js or Python runtime. A `stdio` server needs its command inside the container, so build a derived image that includes it. Prefer `http` for anything that runs elsewhere.

> [!TIP]
> For a few HTTP requests to one service, a [plugin](plugins.md) needs no server. The same page has a template for a small MCP server in a container.

## Steps

::: steps
1. **Create a server file**

   Add one YAML file per server in `/config/mcp/`. The file name is free. Use `http` for a server on the network, `stdio` for a local process.

   ::: code-group
   ```yaml [HTTP]
   id: search                      # lowercase letters and digits, starts with a letter
   transport: http                 # http (streamable HTTP) or stdio
   url: http://search.lan:3000/mcp
   authTokenSecret: search_token   # secret NAME, sent as "Authorization: Bearer <value>"
   toolPrefix: web                 # optional; replaces the id as tool namespace
   untrusted: true                 # tool output is third-party data
   ```

   ```yaml [stdio]
   id: files
   transport: stdio
   command: /usr/local/bin/files-mcp
   args: ["--root", "/data/shared"]
   envSecrets:
     - variable: FILES_API_KEY
       secret: files_api_key
   ```
   :::

   Home Assistant's own MCP server uses the same format, see [Home Assistant MCP](home-assistant-mcp.md) and `deploy/config.example/mcp/ha.yaml`.

2. **Keys**

   | Key | Type | Description |
   |---|---|---|
   | `id` | string | Required. Matches `[a-z][a-z0-9]*`. Unique across files. |
   | `transport` | `http` or `stdio` | Required. |
   | `url` | URL | Required for `http`. Absolute `http` or `https`. |
   | `command`, `args` | string, list | `command` is required for `stdio`. |
   | `toolPrefix` | string | Optional namespace instead of `id`. Same pattern. |
   | `authTokenSecret` | secret name | Optional. Sent as a bearer header. |
   | `envSecrets` | list of `variable` and `secret` | Environment variables of a `stdio` server filled from secrets. |
   | `untrusted` | boolean | Default `false`. Marks every tool's output as third-party data. |
   | `untrustedTools` | list of globs | Marks only matching tools (by the name the server reports). Not allowed together with `untrusted: true`. |
   | `pinTools` | boolean | Default `true`. A tool that is new or changed after the first discovery waits for your approval. |

   Unknown keys are errors. Config never holds secret values, and a literal secret in the file fails loading. See the full reference in [`mcp-servers`](../../configuration/mcp-servers.md).

3. **Set risk rules**

   A tool from an MCP server that no rule in `risk.yaml` matches is in the confirm tier, so every call needs your approval. Add rules to allow read-only tools:

   ```yaml [/config/risk.yaml]
   risk:
     - match: { tool: "search.*" }
       tier: safe
   ```

   The match is a glob on the internal tool id `<namespace>.<name>`. See [risk rules](../risk-rules.md).

4. **Wait for the reload**

   Adding, changing or removing a file takes effect without a restart. Running turns keep their tool list. The next turn sees the change.
:::

## How tools appear

The namespace is the `id` or `toolPrefix`, without any `mcp` prefix. Server `ha` reporting `intent__HassTurnOn` gives the internal id `ha.intent__HassTurnOn` and the model-facing name `ha_intent__HassTurnOn`.

Marshal reserves the namespaces of its built-in tools: `agent`, `memory`, `tasks`, `notifications`, `timers`, `mail`, `rss`, `printer`, `calendar`, `notes`, `places`, `energy`, `artifacts`, `infra`, `repos`, `media`, `music`, `system`. A server that would use one is rejected.

## Untrusted servers

If a server returns text that other people control, such as web search or shared lists, mark it:

- `untrusted: true` for every tool of the server.
- `untrustedTools: ["todo__get_items"]` for single tools, so home control stays trusted.

A run that calls such a tool is tainted with source `mcp:<id>`, its results are wrapped as data, and memory and task writes and device actions in that run need confirmation. After untrusted content, Marshal also asks before every MCP tool the server does not annotate as read-only; the annotations of an `untrusted: true` server are ignored. A glob that matches no reported tool shows a warning for that server on the config view and `/health`. See [untrusted content](../../concepts/untrusted-content.md).

## Show the server's apps

Some servers attach an interactive UI to a tool (MCP Apps): a chart, a player, a form-like view. Marshal shows these UIs in the web chat when you set `apps: true` in the server file. Leave it off for servers you do not trust; `apps: true` together with `untrusted: true` is rejected.

An app is server-authored HTML. Marshal limits what it can do:

- It runs in a sandbox without network access. Apps that load data from the internet do not work.
- It has no forms, pop-ups or navigation, and cannot read Marshal's cookies or data.
- It can call tools of its own server only. Each call runs through the guard as its own run, and confirm-tier calls are denied.
- It cannot write into the conversation. Links it suggests appear below it for you to click.
- A label above the app names the server. Never type a password into an app.

See [MCP apps](../../configuration/mcp-servers.md#mcp-apps) for the details.

## Approve changed tools

Marshal pins every tool definition the first time it sees the server. When the server later adds a tool or changes one, that tool is hidden until you decide:

1. A notification and the health banner say that a tool waits for approval.
2. Open System > Configuration. The pending tool shows its previous and its current definition side by side.
3. Read the description closely. A changed description is how a compromised server would try to instruct the model.
4. Approve or reject. The decision applies from the next turn.

Set `pinTools: false` for a server whose tool list changes often by design. See [tool pinning](../../configuration/mcp-servers.md#tool-pinning).

## Input and background work

Some servers ask you for input during a call, or continue a long call in the background:

- **Input requests** (MCP elicitation) never reach the model. Marshal asks you in the web UI and sends a push with a link. Answer in the Inbox; the call is repeated once with your answer.
- **Server tasks** (MCP tasks extension) become a waiting task. Marshal tells you the work continues and delivers the result when the server reports it done, where you asked.

Details: [input requests](../../configuration/mcp-servers.md#input-requests) and [server tasks](../../configuration/mcp-servers.md#server-tasks).

## Failure handling

A server that fails to start, fails discovery, uses a reserved or duplicate namespace, or has colliding tool names is rejected with an error. Other servers and built-in tools keep working. A server that disconnects is reconnected with backoff, and its tools are hidden while it is down.

## Check that it works

1. Open `/health`. The MCP check reports the connected servers and lists warnings for any server that is down or rejected.
2. Open the config view in the web UI and find your server and its tools.
3. Start a new conversation and ask Marshal to use a tool of the server. A tool without a matching risk rule asks for confirmation first.

## Related

::: cards
- [`mcp-servers` reference](../../configuration/mcp-servers.md)
- [Write a plugin](plugins.md)
- [Risk rules](../risk-rules.md)
- [Tool visibility](../../concepts/tool-visibility.md)
- [Secrets](../secrets.md)
- [Home Assistant MCP](home-assistant-mcp.md)
:::
