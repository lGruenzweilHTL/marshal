---
icon: fa-solid fa-sliders
description: "/config/plugins.yaml holds the settings of your plugins: server URLs, secret names and values."
---

# `plugins.yaml`

`/config/plugins.yaml` holds the settings of your [plugins](plugins-format.md): server URLs, secret names and values. The file is optional. Marshal reloads it without a restart, and changing it needs no new approval.

## Example

```yaml [/config/plugins.yaml]
plugins:
  sunshade:
    connections:
      api:
        url: http://shades.lan/
        authSecret: sunshade_token
    settings:
      maxWind: 35
```

## Keys

| Key | Type | Default | Description |
|---|---|---|---|
| `plugins.<id>.enabled` | boolean | `true` | `false` turns the plugin off. Its approval stays. |
| `plugins.<id>.connections.<name>.url` | URL | none | Address of the server, `http` or `https`. Required when the plugin does not fix the URL, refused when it does. |
| `plugins.<id>.connections.<name>.authSecret` | secret name | none | Secret Marshal authenticates with. Required when the connection authenticates. |
| `plugins.<id>.connections.<name>.username` | string | none | User name, only for basic authentication. |
| `plugins.<id>.connections.<name>.certificateFingerprint` | string | none | SHA-256 fingerprint of the server certificate. Marshal then accepts only that certificate, also a self-signed one. |
| `plugins.<id>.settings.<key>` | depends on the plugin | from the plugin | Value of a setting the plugin declares. |

The names of connections and settings come from the plugin's [`plugin.yaml`](plugins-format.md).

> [!TIP]
> Write fingerprints with colons (`AB:CD:...`). 64 hex digits without colons look like a credential, and Marshal refuses the file.

## Validation

A broken file stops the start. After a failed reload, the previous values stay active.

- `plugins.<id> is not a plugin id; it must match [a-z][a-z0-9]*.`
- `plugins.proxmox is a plugin that is part of Marshal; configure it in the proxmox section of marshal.yaml.`
- `plugins.<id>.connections.<name>.url must be an absolute http or https URL.`
- `plugins.<id>.connections.<name>.authSecret must name a secret.`
- Unknown keys, invalid YAML and literal secrets are refused.

Values that do not fit the plugin, for example text for a number, make only that plugin inactive. A missing URL, secret name or required setting does the same. The plugin's page under **System > Configuration** names the keys.

Settings for a plugin that does not exist are shown in the same place and have no effect.

## Related

::: cards
- [Plugin format](plugins-format.md)
- [Write a plugin](../guides/integrations/plugins.md)
- [Secrets](../guides/secrets.md)
:::
