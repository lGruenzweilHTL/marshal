---
icon: fa-solid fa-download
order: 10
description: "Installiere die Custom-Integration von Marshal, damit Home Assistant Assist-Unterhaltungen an Marshal schickt, und verbinde sie dann mit einem API-Token."
---

# Die Home-Assistant-Komponente installieren

Installiere die Custom-Integration von Marshal, damit Home Assistant Assist-Unterhaltungen an Marshal schickt, und verbinde sie dann mit einem API-Token.

## Bevor du anfängst

- Home Assistant 2026.9.0 oder neuer (die Version in `hacs.json` des Repositorys [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha)).
- Eine laufende Marshal-Instanz, die Home Assistant über HTTP(S) erreicht und die API-Version 1 anbietet. Siehe [Home Assistant verbinden](../getting-started/connect-home-assistant.md).
- Zugriff auf den Marshal-Host oder die Weboberfläche, um ein API-Token zu erstellen.

## Schritte

::: steps
1. **Erstelle ein API-Token**

   Der Installer gibt am Ende einmal ein Token namens `home-assistant` aus. Für ein weiteres nimm das Preset `home-assistant` (Unterhaltung, KI-Aufgaben und die Statistik-Scopes):

   ```sh
   docker compose exec marshal marshal tokens create --name home-assistant-2 --scope home-assistant
   ```

   Oder öffne **Sicherheit** in der Weboberfläche von Marshal und erstelle es dort. Kopiere das Token; es wird einmal angezeigt. Siehe [Authentifizierung](../api/authentication.md).

2. **Kopiere die Integration in Home Assistant**

   Die Integration liegt in ihrem eigenen Repository `marshal-ha`. Wähle einen Weg.

   **Von Hand.** Kopiere `custom_components/marshal` aus diesem Repository in den Ordner `custom_components` deiner Home-Assistant-Konfiguration, sodass `custom_components/marshal/manifest.json` existiert, und starte Home Assistant dann neu.

   **Benutzerdefiniertes Repository in HACS.** Öffne HACS, wähle im Menü **Benutzerdefinierte Repositories**, füge `https://github.com/lGruenzweilHTL/marshal-ha` mit der Kategorie **Integration** hinzu, installiere **Marshal** und starte Home Assistant neu.

3. **Füg die Integration hinzu**

   1. Öffne **Einstellungen > Geräte & Dienste > Integration hinzufügen** und wähle **Marshal**.
   2. Gib die unverschlüsselte HTTP-Adresse von Marshal (`http://<Host>:8080`) und das Token ein. Nicht die HTTPS-Adresse mit Marshals eigenem Zertifikat: Home Assistant kann ihr nicht vertrauen. Siehe [Konfiguration](configuration.md).

4. **Nutze Marshal in einem Sprachassistenten**

   1. Öffne **Einstellungen > Sprachassistenten** und öffne einen Assistenten oder füge einen hinzu.
   2. Setz **Konversationsagent** auf **Marshal**.
   3. Schalte **Befehle bevorzugt lokal verarbeiten** aus. Ist es an, beantwortet Home Assistant Sätze, die es erkennt, und Marshal sieht sie nie.
   4. Wähle wie gewohnt Engines für Spracherkennung und Sprachausgabe.

   Zu Satelliten und Pipelines siehe [Assist-Pipeline](../guides/voice/assist-pipeline.md) und [Satelliten](../guides/voice/satellites.md).
:::

## Prüfen, ob es funktioniert

Öffne den Assist-Dialog in Home Assistant, wähle den Assistenten, der Marshal nutzt, und tippe eine Frage. Marshal antwortet. Unter der Integration erscheint ein Marshal-Gerät mit einer Konversationsentität.

## Verwandte Seiten

::: cards
- [Konfiguration](configuration.md)
- [Fehlerbehebung](troubleshooting.md)
:::
