---
icon: fa-solid fa-puzzle-piece
description: "Give Marshal new tools and skills with a plugin: write a short script, check it, approve it and use it."
---

# Write a plugin

Give Marshal new tools and skills with a plugin: write a short script, check it, approve it and use it.

## Choose a level

| You need | Use |
|---|---|
| Instructions only, with tools Marshal already has | A [skill](../skills.md) |
| A few HTTP requests to a service and a compact answer | A plugin with a script (this page) |
| Another language, libraries, stored data or long work | A [container plugin](#write-a-container-plugin), which is an MCP server you run |
| Code from somebody you do not trust | A container plugin, isolated by Docker |

Marshal's sandbox limits what a script can reach. It is a second barrier, not a replacement for reading the code before you approve it.

## Before you start

- Write access to `/config`.
- An account with the `admin` scope, to approve the plugin.
- For a service with a token: a secret that holds it, see [secrets](../secrets.md).

## Steps

::: steps
1. **Copy the template**

   Copy [`templates/plugins/`](https://github.com/lGruenzweilHTL/marshal/tree/master/templates/plugins) to a folder on your computer. The plugin is the folder `example`. `marshal.d.ts` next to it gives your editor completion for the `marshal` object.

   To make it your own, rename the folder and set the same name as `id` in `plugin.yaml`.

2. **Declare what the plugin may do**

   Edit `plugin.yaml`: the servers it talks to, the settings and the tools. Declare as little as possible, because you approve exactly this list. Leave out `tier` and `trustedOutput` when you are not sure; the defaults are the careful choice. See the [plugin format](../../configuration/plugins-format.md).

3. **Write the functions**

   Export one function per tool from `plugin.js`. Return a few named values, not the whole response of the service: the model reads every character.

4. **Check the folder**

   ```sh
   docker run --rm -v "$PWD/example:/plugins/example:ro" <marshal-image> plugins validate /plugins/example
   ```

   The command prints what the plugin may do, or every error with file, line and column.

5. **Install it**

   Copy the folder to `/config/plugins/example/`. Marshal sends you a notification that the plugin waits for approval.

6. **Set its values**

   Add URLs, secret names and settings to [`/config/plugins.yaml`](../../configuration/plugins-yaml.md). The template works without any and reports the weather of Vienna until you set `latitude` and `longitude`.
:::

## Approve a plugin

1. Open **System > Configuration** and choose the plugin.
2. Read **What it may do**. Text in bold marks the rights that need your attention.
3. Read the files, then choose **Approve**.

The tools are available from the next message on. An approval covers exactly the files you saw. After any change, the plugin is inactive until you approve it again. The page then shows the differences and marks changed rights. **Withdraw approval** turns the plugin off at once.

### What to check

- **Servers:** Do you know each address? A plugin can send its arguments and the answers of its servers to every server on the list.
- **Runs without asking:** Is every such tool harmless, also when the model calls it by mistake?
- **Can change things:** Does the tool need more than `GET`?
- **Its results are trusted:** Can other people write text that ends up in the result? Then it must not be trusted.
- **Descriptions and skills:** Both go into the model's prompt. Look for instructions that have nothing to do with the plugin.
- **Code:** Is it readable? Reject code that hides what it does.

## Check that it works

1. Ask "What is the weather at home?" The answer names the temperature.
2. Open the run under **Runs**. It shows the call of `example.current`.

## Write a container plugin

A container plugin is an MCP server in its own container. Marshal does not start or manage it.

1. Copy [`templates/container-plugin/`](https://github.com/lGruenzweilHTL/marshal/tree/master/templates/container-plugin) into a folder `dice` next to your `docker-compose.yml`. It holds a small Python server, a `Dockerfile`, a Compose service and the file for Marshal.
2. Add the service from `compose.yaml` to your `docker-compose.yml` and start it with `docker compose up -d dice`.
3. Copy `dice.yaml` to `/config/mcp/dice.yaml`. Marshal connects without a restart.
4. Ask "Roll two dice." Marshal asks for confirmation, because tools of MCP servers are in the confirm tier until a [risk rule](../risk-rules.md) says otherwise.

The example publishes no port, so only containers of the same Compose network reach it. For a server elsewhere, use authentication. See [add a custom MCP server](custom-mcp-servers.md).

## Troubleshooting

| Problem | Cause and fix |
|---|---|
| The plugin has errors | Its page lists them with file and line. |
| "needs settings" | A URL, secret name or required value is missing. The page shows the lines for `plugins.yaml`. |
| `plugin.failed` | The script threw an error. Marshal's log names the line. |
| `<id>.unavailable` | The server did not answer, its certificate is not accepted, or the secret is not set. |
| The plugin is inactive after an edit | Any change needs a new approval. |
| The plugin is active, but its tools are missing | Another source uses its id, usually an MCP server. Rename one of them. |

## Related

::: cards
- [Plugin format](../../configuration/plugins-format.md)
- [`plugins.yaml`](../../configuration/plugins-yaml.md)
- [Add a custom MCP server](custom-mcp-servers.md)
- [Security model](../../concepts/security-model.md)
:::
