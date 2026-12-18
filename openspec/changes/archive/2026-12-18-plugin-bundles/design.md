# Design

## Context

Motivation and scope: see proposal.md. What exists and is reused:

- `IToolSourceProvider` adds tool sources at runtime (MCP servers use it); `ToolRegistry` rejects a bad source as a unit.
- `RuleBasedRiskEngine.DefaultTier` raises every tool with `IsBuiltIn = false` to at least `confirm`.
- MCP tool pins are the model for approvals: rows without an owner, a pending list, an admin decision, a health warning,
  a notification. Pins trust the first discovery; plugins must not, because their code runs inside Marshal.
- `GuardedToolCallPipeline` taints and wraps successful results only. The text of a *failed* call reaches the model
  unwrapped, which matters for scripts that copy a response into an error.
- The Proxmox integration is 439 lines of C# with 22 tests, reads two endpoints and aggregates them. That is too much
  for a declarative response mapping, so plugins need real code.

### What a spike with Jint 4.18.2 showed

One engine per call, a blocking host function, limits of 32 MB, 2 million statements and 2 s:

| Script | Result |
|---|---|
| endless loop, also in `try`/`catch`/`finally` | stopped, not catchable |
| endless allocation, huge `repeat`, `padStart`, `join`, recursion, bad regex | stopped |
| endless waiting in host calls | stopped by the cancellation token at 2 s |
| `new Uint8Array(1e9)` | **succeeds**: typed arrays are not counted |
| `eval`, `constructor('...')()` | **runs**, unless string compilation is disabled |
| 60 nested `[a, a]`, serialized by the host | **51 s and 2 GB**: serialization is outside every limit |
| `async` export | returns an empty object instead of a value |

The bold rows drive decisions 4 and 5. Each row becomes a test.

A second probe during implementation found more gaps. A stack overflow ends the whole .NET process, so these matter
most:

| Input | Result without further measures |
|---|---|
| array nested 100 000 deep, then `JSON.stringify`, `String()`, `join` or `flat(Infinity)` | **process ends** (stack overflow); with a larger stack it runs for minutes without a limit check |
| `JSON.stringify([1], (k, v) => [v])` | **process ends** |
| generators or iterators that call each other 10 000 deep | **process ends**: Jint does not count them as nested calls |
| source with `1+1+1+...` or `x.a.a.a...` 100 000 deep | parses; **process ends** when it runs |
| `plugin.yaml` with 100 000 times `[` | **process ends** while loading, before any approval |
| `'a'.repeat(20000).replaceAll('a', 'b'.repeat(20000))`, `encodeURIComponent` of a long text | succeeds with 700 to 900 MB |

## Goals / Non-Goals

**Goals**
- A reviewer can judge a plugin from `plugin.yaml` and one short script.
- The sandbox stays correct if Jint adds globals or if a limit has a gap.
- The Proxmox move changes nothing a user can see.

**Non-Goals**
- Isolation against a hostile plugin that an admin approved. Jint runs in Marshal's process, and its limits are
  cooperative. Review is the first barrier, the sandbox the second. Untrusted vendors belong in a container plugin.
- A general scripting API. Scripts turn arguments and HTTP responses into results, nothing more.

## Decisions

### 1. Two levels, one of them new

| Level | For | Runs | Reaches Marshal through |
|---|---|---|---|
| JavaScript plugin | REST calls and data shaping | in Marshal, in Jint | this change |
| Container plugin | other languages, libraries, state | wherever the user runs it | MCP, as today |

.NET assemblies were rejected: they would run with Marshal's full rights and cannot be limited. WebAssembly was
rejected: it isolates better, but the approved file would be a binary nobody can review. JavaScript in Jint needs no
native code and stays readable.

### 2. Files

```
/config/plugins.yaml                 user values
/config/plugins/sunshade/
  plugin.yaml  plugin.js  skills/shade-advice/SKILL.md
```

```yaml
# plugin.yaml: what the plugin may do
apiVersion: 1
id: sunshade
name: Sunshade
version: 1.0.0
description: Sunshades and awnings, position and wind protection
connections:
  api:                               # no url: the user sets it
    auth: { type: header, name: Authorization, format: "Bearer {secret}" }
settings:
  maxWind: { type: number, default: 40, description: Wind speed in km/h above which shades stay in }
tools:
  status:
    description: Position of every sunshade.
    parameters: { type: object, properties: {} }
    tier: safe
    trustedOutput: true
  set:
    description: Moves one sunshade.
    parameters: { type: object, properties: { name: { type: string }, position: { type: integer } }, required: [name, position] }
    methods: [GET, POST]             # tier stays confirm
```

```yaml
# plugins.yaml: where and with which secret
plugins:
  sunshade:
    connections: { api: { url: "http://shades.lan/", authSecret: sunshade_token } }
    settings: { maxWind: 35 }
```

```js
// plugin.js: one exported function per tool, same name
export function status(args, marshal) {
  return marshal.http.get("api", "shades").json().map(s => ({ name: s.name, position: s.pos }));
}
```

The manifest names no hosts of the user and no secrets, so a plugin can be shared unchanged. `apiVersion` is the version
of the manifest and script contract and lives in code, like the public API versions. `auth.format` may use `{secret}`
and `{settings.<key>}`; Proxmox needs both.

### 3. Approval covers files, not user values

The fingerprint is SHA-256 over the sorted relative paths and contents. The catalog reads all files once into memory,
hashes those bytes and only ever runs those bytes, so a file that changes later cannot slip in. Before approval the
script is parsed (to check syntax and exports) but never run.

Changing `plugins.yaml` needs no new approval. It is the operator's own file, like `marshal.yaml`, and the approval
screen shows the effective URL and secret names. Binding them to the approval would ask for a new review for every
moved server.

The approval row keeps the approved files, at most 1 MB, so the screen can show differences. States are `pending`,
`approved` and `rejected`. Restoring the approved content matches the approved fingerprint again and needs no decision.

### 4. Script host

- One `Engine` per call on its own thread, at most 4 at once. The parsed module is cached per fingerprint. A fresh engine
  costs a few milliseconds, which an HTTP call hides.
- Scripts are synchronous: `marshal.http` blocks the script's thread. This is simpler to write and review, and it keeps
  Jint's memory counter correct, because that counts allocations of one thread. Exported `async` functions are rejected.
- Globals are an **allowlist**. Everything not on it is deleted before the script loads, which removes typed arrays,
  `ArrayBuffer`, `ShadowRealm` and whatever a later Jint version adds. A test compares the remaining names with the list.
- String compilation, module loading and .NET interop are off. The host is exposed as functions that take and return
  strings; a small prelude written by Marshal builds the `marshal` object from them.
- Limits are checked before every statement, and a built-in runs none. Built-ins that allocate are therefore wrapped in
  script functions, so `sizes.map('x'.repeat, 'x')` is checked at every call; global `match` is written in script.
- Built-ins that recurse or grow without a limit check are replaced in the prelude: `JSON.stringify` is the bounded
  writer of decision 5 (value only, no replacer or indent), `join`, `toString` and `flat` of arrays count their depth,
  `replace`, `replaceAll`, `split`, `concat`, `normalize` and the URI functions are bounded, iterator helpers are removed.
- The check at load time also refuses `async`, generators, BigInt literals (their arithmetic cannot be interrupted) and
  syntax trees or YAML nested deeper than a fixed depth.
- Script threads have a 128 MB stack of which a script may use 4 MB, checked before every statement. The rest is for
  ending the script: Jint catches and rethrows at every level, which takes several times the stack of the call itself.
- The caller does not depend on the script thread ending: when the time is over, the call fails even if a native
  function still runs; that thread keeps its place among the four until it ends.
- Limits are constants: 30 s in total, 10 s per request, 64 MB, 5 million statements, call depth 200, 500 ms per regular
  expression, 20 requests, 5 MB per response, 256 KB per result. One cancellation token ends script and HTTP together.

`marshal` offers `http.get`, `http.request`, `settings`, `language`, `timeZone`, `now()`, `log(text)` and
`fail(code, message)`.

### 5. Results

Results are written by Marshal's own JSON writer that counts bytes and depth and checks the token while it walks the
value. Strings are passed as text. `JSON.stringify` of Jint or a conversion to .NET objects is not used for results.

### 6. HTTP

`PluginHttpClient` builds the final URI, then compares scheme, host, port and base path with the connection, after
normalizing, so encoded dots and `//host` are covered by one check. Handlers have redirects and cookies off and are
cached per URL and certificate fingerprint. Scripts may set a body (`json`, `form`, `text`) and `Accept`; other headers
come from the manifest. `GET` is retried on connection errors, 429 and 5xx within the call's time, like the resilience handler of the Proxmox client;
other methods are never retried. Query strings are never logged, and connection errors are replaced by a message of
Marshal's own.

### 7. Tier and trust

`IToolSource` gets `TrustsDeclaredTiers`, false by default. It is true for built-in sources and for approved plugins and
is carried to `RegisteredTool`; `DefaultTier` uses it instead of `IsBuiltIn`. `IsBuiltIn` keeps its other meanings
(reserved namespaces, order, MCP Apps). `risk.yaml` is evaluated before the default as today, so plugins cannot loosen a
rule.

Error text written by a script goes to the model only for tools with trusted output. Otherwise the pipeline gap named in
Context would let a web page speak to the model without taint.

| Tools | Tier | Hidden when |
|---|---|---|
| plugin tools | `tier` of the approved manifest, default `confirm`; escalated to `confirm` in tainted runs when the tool persists or may send anything but `GET`; `risk.yaml` wins | plugin not approved, disabled, invalid, or a required URL or setting is missing; plus the usual visibility filter |
| `infra.overview`, `infra.guests`, `infra.storage`, `infra.tasks` | `safe`, unchanged | no `proxmox.url`, unchanged |

Marshal adds no other model-facing tool.

### 8. Bundled plugins are embedded

Bundled plugins live in `src/Marshal.Plugins/Bundled/<id>/` and are embedded in the assembly. They are then as trusted as
the code around them, need no approval and cannot be changed on disk. `namespace` is a manifest key only they may use.

Proxmox keeps `ProxmoxOptions` and its startup validation, moved to `Marshal.Plugins`; `ProxmoxPluginSettings` maps the
section to plugin settings. The 22 existing tests move first and run against both versions. Two details need care: times
must keep their current text format, and 401/403 must still say that the token was rejected.

### 9. Interfaces

| New interface | Purpose | v1 implementation |
|---|---|---|
| `IPluginSource` | finds bundles and their files | `DirectoryPluginSource`, `EmbeddedPluginSource` |
| `IPluginSettingsSource` | user values of a plugin | `YamlPluginSettings`, `ProxmoxPluginSettings` |
| `IPluginApprovals` | approval rows | `EfPluginApprovals` (`Marshal.Data`) |
| `IPluginCatalog` | all plugins with state, permissions, errors | `PluginCatalog` |
| `IPluginScriptHost` | parses and runs a script | `JintScriptHost` |
| `IPluginHttp` | requests of one call | `PluginHttpClient` |
| `ISkillSource` | one origin of skills | `FileSkillCatalog`, `PluginSkillSource` |

`ISkillCatalog` becomes a composite over `ISkillSource`, files first, so a user's skill wins over a plugin's. Interfaces
used across projects are in `Marshal.Abstractions`; the rest stay in `Marshal.Plugins`, which is the only project that
references Jint. Plugin sources are registered after MCP, so on a namespace clash the MCP server keeps it.

### 10. API and data

- `GET /api/v1/config/plugins`, `GET /api/v1/config/plugins/{id}` (admin scope), `POST /api/v1/config/plugins/{id}/decision`
  with `{ fingerprint, approve }` (signed-in admin). Rejecting an approved plugin withdraws the approval.
- Table `plugin_approvals`: `plugin_id` (key), `fingerprint`, `state`, `approved_fingerprint`, `approved_files`,
  `first_seen`, `decided_at`, `decided_by`. Instance configuration without `owner_id`, like the MCP pins.

## Risks / Trade-offs

- [A Jint built-in allocates a lot between two limit checks] → allowlisted globals, caps on arrays, responses and
  results, at most 4 calls, approval. Known gap: `{...text}`, `{...rest} = text` and `for (key in text)` with a text of
  millions of characters are syntax, cannot be wrapped and can use gigabytes. A memory limit on the container remains
  the last resort; the docs say so.
- [Admins approve without reading] → the permission summary comes first, cautious defaults make anything unusual visible,
  changed permissions are marked on updates.
- [A plugin sends data to its own server] → possible by design for an approved plugin. Only its arguments and its
  responses are reachable; the author guide and the screen say this.
- [Jint 5 changes behavior] → exact version pin, one project uses it, the sandbox tests describe the needed behavior.
- [The contract freezes too early] → `apiVersion`, a small `marshal` object, and Proxmox as a real user of it.
- [Plugin skills are instructions the agent trusts] → they are part of the approved files and shown as text.
- [.NET's file watcher misses folders that are created in quick succession, which is what copying a plugin in does] → the plugin folder is also compared every 5 seconds by names, sizes and times (`FolderCheck`). The other
  hot-reloaded folders (`mcp/`, `skills/`, `templates/`) still depend on events alone; that is older behavior and not
  part of this change.

## Migration Plan

1. One additive migration. No configuration change.
2. Proxmox moves last, after the runtime is tested. Its old project is deleted in the same step.
3. Rollback: the previous image ignores `plugins/`, `plugins.yaml` and the new table, and has the compiled Proxmox
   integration.
