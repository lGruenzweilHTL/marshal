---
icon: fa-solid fa-house-signal
order: 40
description: "Install the Marshal integration, give it an API token and select Marshal as the conversation agent of an Assist pipeline."
---

# Connect Home Assistant

Install the Marshal integration, give it an API token and select Marshal as the conversation agent of an Assist pipeline.

## Before you start

- A running Marshal ([quick start](quick-start.md)) that Home Assistant can reach over the network.
- The token and address from the end of the installer. Lost them? Step 2 creates a new token.
- Home Assistant 2026.9.0 or newer.

## Steps

::: steps
1. **Install the integration**

   Copy `custom_components/marshal` from the [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha) repository into the `custom_components` folder of your Home Assistant configuration, so that `custom_components/marshal/manifest.json` exists. Restart Home Assistant. For HACS and details see [installing the component](../home-assistant-component/installation.md).

2. **Get the API token**

   The installer created a token named `home-assistant` and printed it once, together with the address. Use it. If you did not copy it, create another one (a token is shown once and cannot be read again):

   ```sh
   docker compose exec marshal marshal tokens create --name home-assistant-2 --scope home-assistant
   ```

   The scope `home-assistant` is a preset: it grants conversation, AI tasks and the statistics sensors. A token with only `conversation:write` works for voice but gives no AI tasks and no sensors. In the web interface, **Security** creates tokens too.

3. **Add the integration**

   In Home Assistant open **Settings, Devices & services, Add integration, Marshal**. Enter Marshal's plain HTTP address from the installer (for example `http://10.0.0.35:8080`, including a path base if you use one) and the token. Do not use the HTTPS address with Marshal's own certificate: the integration cannot accept a certificate that Home Assistant does not trust. With a domain and a public certificate you can enter `https://<domain>`. The setup checks that Marshal is reachable, supports API version 1 and accepts the token.

4. **Select Marshal in a pipeline**

   1. Open **Settings, Voice assistants** and select your assistant.
   2. Set **Conversation agent** to **Marshal**.
   3. Turn **Prefer handling commands locally** off. Otherwise Home Assistant answers recognised sentences itself and Marshal never sees them.

5. **Let Marshal read and control your home (optional)**

   If you gave the installer Home Assistant's address and a long-lived token of an administrator, this is done. Otherwise run the installer again ([change settings](../installation/installer-questions.md#run-it-again-to-change-settings)) or do it by hand: [connect Home Assistant](../guides/integrations/home-assistant.md).

   Home Assistant needs the integration **Model Context Protocol** (older versions: **Model Context Protocol Server**). Marshal uses its address `/api/mcp/assist`: through it the model reaches only the entities you exposed to Assist. See [what the model can reach](../guides/integrations/home-assistant-mcp.md#what-the-model-can-reach).
:::

## Check that it works

Open the Assist dialog in Home Assistant and type a question. Marshal's reply appears. A run shows up under **Runs** in the web interface.

## Troubleshooting

See [component troubleshooting](../home-assistant-component/troubleshooting.md).

## Related

::: cards
- [Home Assistant integration guide](../guides/integrations/home-assistant.md)
- [Satellites](../guides/voice/satellites.md)
:::
