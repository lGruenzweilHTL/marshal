---
icon: fa-solid fa-trash-can
order: 80
description: "Entferne Marshal und entscheide, was du behältst."
---

# Deinstallieren

Entferne Marshal und entscheide, was du behältst.

## Bevor du anfängst

- Exportiere, was du behalten willst: Gedächtnisexporte und Datenbankkopien in `/data/backups`, das Notizen-Repository in `/data/notes`, Artefakte in `/data/artifacts`.

## Schritte

::: steps
1. **Entferne die Home-Assistant-Integration**

   Lösche in Home Assistant den Integrationseintrag **Marshal**, entferne `custom_components/marshal` und starte neu. Stell in deinen Assist-Pipelines einen anderen Konversationsagenten ein.

2. **Stoppe Marshal**

   Im Installationsordner (dem mit `compose.yaml`):

   ```sh
   docker compose down
   ```

   Die Volumes (`marshal-data`, `ollama-models` und mit einer Domain `caddy-data`) bleiben dabei erhalten.

3. **Lösche die Daten (optional)**

   > [!WARNING]
   > Das löscht Datenbank, Schlüssel für die Verschlüsselung, Backups, Artefakte und den Notizen-Klon endgültig.

   ```sh
   docker compose down --volumes
   ```

   Entferne den Installationsordner: `config/`, `secrets/`, `backups/` und den Ordner `caddy/`. Hast du Marshals Root-Zertifikat auf Geräten installiert, entferne es dort ebenfalls (es trägt den Namen deines Hosts). Widerrufe vor dem Löschen bei den jeweiligen Diensten das langlebige Home-Assistant-Token, die API-Schlüssel und OAuth-Clients, die du Marshal gegeben hast, und die Webhook-Tokens (`marshal tokens revoke <id>`).

4. **Entferne die Images**

   ```sh
   docker image rm ghcr.io/lgruenzweilhtl/marshal
   ```

   Hast du das Image selbst gebaut, entferne stattdessen `marshal:local` (oder `marshal:latest`). Die Images von Ollama und Caddy haben eigene Namen (`ollama/ollama`, `caddy`).
:::

## Verwandte Seiten

::: cards
- [Backups und Wiederherstellung](../guides/backups-and-restore.md)
:::
