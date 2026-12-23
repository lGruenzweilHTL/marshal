---
icon: fa-solid fa-house-signal
order: 40
description: "Installiere die Marshal-Integration, gib ihr ein API-Token und wähle Marshal als Konversationsagenten einer Assist-Pipeline."
---

# Home Assistant verbinden

Installiere die Marshal-Integration, gib ihr ein API-Token und wähle Marshal als Konversationsagenten einer Assist-Pipeline.

## Bevor du anfängst

- Ein laufendes Marshal ([Schnellstart](quick-start.md)), das Home Assistant über das Netzwerk erreicht.
- Das Token und die Adresse vom Ende des Installers. Verloren? Schritt 2 erstellt ein neues Token.
- Home Assistant 2026.9.0 oder neuer.

## Schritte

::: steps
1. **Installiere die Integration**

   Kopiere `custom_components/marshal` aus dem Repository [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha) in den Ordner `custom_components` deiner Home-Assistant-Konfiguration, sodass `custom_components/marshal/manifest.json` existiert. Starte Home Assistant neu. Zu HACS und Details siehe [die Komponente installieren](../home-assistant-component/installation.md).

2. **Hol das API-Token**

   Der Installer hat ein Token namens `home-assistant` erstellt und es einmal zusammen mit der Adresse ausgegeben. Nimm es. Hast du es nicht kopiert, erstelle ein weiteres (ein Token wird nur einmal angezeigt und lässt sich nicht erneut lesen):

   ```sh
   docker compose exec marshal marshal tokens create --name home-assistant-2 --scope home-assistant
   ```

   Der Scope `home-assistant` ist ein Preset: Er gibt Unterhaltung, KI-Aufgaben und die Statistik-Sensoren frei. Ein Token nur mit `conversation:write` funktioniert für Sprache, liefert aber keine KI-Aufgaben und keine Sensoren. In der Weboberfläche erstellt auch **Sicherheit** Tokens.

3. **Füge die Integration hinzu**

   Öffne in Home Assistant **Einstellungen, Geräte & Dienste, Integration hinzufügen, Marshal**. Gib die unverschlüsselte HTTP-Adresse von Marshal aus dem Installer ein (zum Beispiel `http://10.0.0.35:8080`, mit Pfad-Basis, falls du eine nutzt) und das Token. Nimm nicht die HTTPS-Adresse mit Marshals eigenem Zertifikat: Die Integration kann kein Zertifikat akzeptieren, dem Home Assistant nicht vertraut. Mit einer Domain und öffentlichem Zertifikat kannst du `https://<Domain>` eingeben. Die Einrichtung prüft, ob Marshal erreichbar ist, API-Version 1 unterstützt und das Token annimmt.

4. **Wähle Marshal in einer Pipeline aus**

   1. Öffne **Einstellungen, Sprachassistenten** und wähle deinen Assistenten.
   2. Setz **Konversationsagent** auf **Marshal**.
   3. Schalte **Befehle bevorzugt lokal verarbeiten** aus. Sonst beantwortet Home Assistant erkannte Sätze selbst, und Marshal sieht sie nie.

5. **Lass Marshal dein Zuhause lesen und steuern (optional)**

   Hast du dem Installer die Adresse von Home Assistant und ein langlebiges Token eines Administrators gegeben, ist das erledigt. Sonst starte den Installer erneut ([Einstellungen ändern](../installation/installer-questions.md#erneut-starten-um-einstellungen-zu-ändern)) oder mach es von Hand: [Home Assistant verbinden](../guides/integrations/home-assistant.md).

   Home Assistant braucht die Integration **Model Context Protocol** (ältere Versionen: **Model Context Protocol Server**). Marshal nutzt ihre Adresse `/api/mcp/assist`: Darüber erreicht das Modell nur die Entitäten, die du für Assist freigegeben hast. Siehe [was das Modell erreichen kann](../guides/integrations/home-assistant-mcp.md#was-das-modell-erreichen-kann).
:::

## Prüfen, ob es funktioniert

Öffne den Assist-Dialog in Home Assistant und tippe eine Frage. Die Antwort von Marshal erscheint. In der Weboberfläche taucht ein Durchlauf unter **Läufe** auf.

## Fehlerbehebung

Siehe [Fehlerbehebung der Komponente](../home-assistant-component/troubleshooting.md).

## Verwandte Seiten

::: cards
- [Anleitung zur Home-Assistant-Integration](../guides/integrations/home-assistant.md)
- [Satelliten](../guides/voice/satellites.md)
:::
