---
icon: fa-solid fa-puzzle-piece
description: "A plugin is a folder /config/plugins/<id>/ with a plugin.yaml, an optional script plugin.js and optional skills."
---

# Plugins (`plugins/*/plugin.yaml`)

A plugin is a folder `/config/plugins/<id>/` that adds tools and skills to Marshal. It is inactive until an admin [approves](../guides/integrations/plugins.md#approve-a-plugin) its exact files. Marshal notices new and changed files without a restart.

| File | Required | Purpose |
|---|---|---|
| `plugin.yaml` | yes | What the plugin may do. This page describes it. |
| `plugin.js` | with tools | One JavaScript module that exports a function per tool. |
| `skills/<name>/SKILL.md` | no | [Skills](skills-format.md) that load with the plugin. |

A plugin needs at least one tool or skill. Other text files are allowed and shown for review. The limits are 64 files, 256 KB per file and 1 MB in total. Binary files, symbolic links, control characters, unusual line breaks (a lone CR, U+2028, U+2029) and characters that change the text direction are refused, because they can hide code from a reader.

## Example

```yaml [/config/plugins/sunshade/plugin.yaml]
apiVersion: 1
id: sunshade
name: Sunshade
version: 1.0.0
description: Sunshades and awnings, position and wind protection

settings:
  maxWind: { type: number, default: 40, description: Wind speed in km/h above which shades stay in }

connections:
  api:
    auth: { type: header, name: Authorization, format: "Bearer {secret}" }

tools:
  status:
    description: Position of every sunshade.
    parameters: { type: object, properties: {} }
    tier: safe
  set:
    description: Moves one sunshade to a position in percent.
    parameters:
      type: object
      properties:
        name: { type: string }
        position: { type: integer, minimum: 0, maximum: 100 }
      required: [name, position]
    methods: [GET, POST]
```

## Keys

| Key | Type | Default | Description |
|---|---|---|---|
| `apiVersion` | integer | required | Version of the plugin format. Supported: `1`. |
| `id` | string | required | Matches `[a-z][a-z0-9]*` and equals the folder name. Also the namespace of the tools. Ids of bundled plugins and [reserved namespaces](mcp-servers.md) are refused. |
| `name` | string | required | Display name, at most 60 characters. |
| `version` | string | required | Your version text. Marshal shows it and never interprets it. |
| `description` | string | required | One line about the plugin, at most 300 characters. [Tool retrieval](marshal-yaml/tools.md) uses it to find the tools. |
| `settings` | map | `{}` | Values the user can set. |
| `connections` | map | `{}` | Servers the script may reach. |
| `tools` | map | `{}` | Tools by name: lowercase letters, digits and `_`. |

Unknown keys are errors, and so are YAML anchors and aliases.

### `settings.<key>`

| Key | Type | Default | Description |
|---|---|---|---|
| `type` | `string`, `number`, `integer` or `boolean` | required | Type of the value. |
| `description` | string | required | What the value does. |
| `default` | same as `type` | none | Without a default, the user has to set the value. |

### `connections.<name>`

| Key | Type | Default | Description |
|---|---|---|---|
| `url` | `https` URL | none | Fixes the server. Without it, the user sets the URL in [`plugins.yaml`](plugins-yaml.md). |
| `auth.type` | `none`, `header`, `query` or `basic` | `none` | How Marshal authenticates. The user names the secret; the script never sees it. |
| `auth.name` | string | required with `header` and `query` | Name of the header or the query parameter. |
| `auth.format` | string | `{secret}` | Value with the placeholders `{secret}` and `{settings.<key>}`. |

### `tools.<name>`

| Key | Type | Default | Description |
|---|---|---|---|
| `description` | string | required | Tells the model what the tool does and when to use it. |
| `parameters` | JSON schema | required | Arguments, with `type: object`. An invalid schema is an error. |
| `tier` | `safe` or `confirm` | `confirm` | Default [tier](../concepts/risk-and-confirmation.md). `risk.yaml` can change it. |
| `trustedOutput` | boolean | `false` | `true` only when results never hold text that other people can write. Otherwise the run counts as [tainted](../concepts/untrusted-content.md). |
| `methods` | list | `[GET]` | HTTP methods the tool may send: `GET`, `POST`, `PUT`, `PATCH`, `DELETE`. |
| `persists` | boolean | `false` | Set it when the tool changes something Marshal reads later. Always `true` when `methods` has more than `GET`. |
| `fillers` | `de`, `en` | none | Short sentence spoken while the tool runs. |

## The script

`plugin.js` exports one function per tool, with the name of the tool. It gets the arguments and the `marshal` object and returns the result as text or as a value Marshal writes as JSON.

```js [/config/plugins/sunshade/plugin.js]
export function status(args, marshal) {
  const response = marshal.http.get('api', 'shades');
  if (!response.ok) marshal.fail('unavailable', `The bridge answered ${response.status}.`);
  return response.json().map(shade => ({ name: shade.name, position: shade.position }));
}

export function set(args, marshal) {
  marshal.http.request('api', { method: 'POST', path: 'move', json: args });
  return 'The shade is moving.';
}
```

| `marshal` | Description |
|---|---|
| `http.get(connection, path, options?)` | Sends a `GET` request. Options: `query`, `accept`. |
| `http.request(connection, options)` | Sends a request. Options: `method`, `path`, `query`, `accept` and one of `json`, `form`, `text`. |
| `settings` | Values of the declared settings. |
| `language`, `timeZone` | `de` or `en`, and the IANA name of the user's time zone. |
| `now()` | Current time in the user's time zone as ISO 8601 text, for example `2026-12-17T20:07:04+01:00`. For milliseconds, use `Date.now()`. |
| `log(text)` | Writes a line to Marshal's log. |
| `fail(code, message)` | Ends the call with the error `<id>.<code>`. |

A response has `status`, `ok`, `contentType`, `text()` and `json()`. Redirects are not followed. Marshal repeats a failed `GET` up to two times, other methods never.

The template folder has a TypeScript definition, [`marshal.d.ts`](https://github.com/lGruenzweilHTL/marshal/blob/master/templates/plugins/marshal.d.ts), for completion in your editor.

### What a script cannot do

- Reach anything but its connections: no `fetch`, files, processes, timers, environment or other packages. Paths cannot leave the connection's URL.
- See a secret, its name or the authentication header.
- Use `import`, `async`, `await`, generator functions, BigInt, `eval` or WebAssembly.
- Keep values between calls. Each call starts fresh.

### Limits

Marshal fixes these limits for every call:

| What | Limit |
|---|---|
| Time of a call, waiting included | 30 seconds |
| Time of one request | 10 seconds |
| Requests per call | 20 |
| Size of one response | 5 MB |
| Size of the result | 256 KB |
| Memory | 64 MB in total, freed memory included |
| Statements | 5 million |
| Calls of all plugins at once | 4 |

### Errors

| Code | Meaning |
|---|---|
| `<id>.unavailable` | A server did not answer, or a secret is missing. |
| `<id>.<code>` | Your script called `marshal.fail`. |
| `plugin.failed` | The script threw an error. The log names the plugin, the tool and the line. |
| `plugin.limit` | The call reached a limit. |
| `plugin.output_too_large` | The result is larger than 256 KB. |

The model sees the message of `marshal.fail` only for tools with `trustedOutput: true`. For all others it sees the code, so a web page cannot speak to the model through an error.

## Validation

`marshal plugins validate <dir>` checks a folder without starting Marshal ([command line](../reference/cli.md#marshal-plugins-validate)). The plugin's page under **System > Configuration** shows the same errors with file, line and column.

## Related

::: cards
- [Write a plugin](../guides/integrations/plugins.md)
- [`plugins.yaml`](plugins-yaml.md)
- [MCP servers](mcp-servers.md)
:::
