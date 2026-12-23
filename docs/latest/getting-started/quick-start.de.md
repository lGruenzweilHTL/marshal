---
icon: fa-solid fa-play
order: 30
description: "Installiere Marshal mit einem Befehl, erstelle das Admin-Konto und sende eine erste Nachricht."
---

# Schnellstart

Installiere Marshal mit einem Befehl, erstelle das Admin-Konto und sende eine erste Nachricht. Am Ende hast du eine funktionierende Weboberfläche in deinem Netzwerk.

## Bevor du anfängst

- Ein Linux-Host mit Docker und dem Compose-Plugin ([Voraussetzungen](requirements.md)). Du brauchst weder git noch den Quellcode.
- Etwa 26 GB freier Speicherplatz für die lokalen Standardmodelle und Geduld: Der Download dauert. Ohne NVIDIA-GPU antworten diese Modelle langsam; der Installer warnt dich und lässt dich ein kleineres Modell oder einen Cloud-Anbieter wählen.
- Führe den Installer als dein eigener Benutzer aus (in der Gruppe `docker`), nicht als root.

## Schritte

::: steps
1. **Installer ausführen**

   ```sh
   curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/latest/download/install.sh | sh
   ```

   Er fragt nach einem Installationsordner (nimm `./marshal`) und startet dann den Setup-Assistenten.

2. **Fragen beantworten**

   Jede Frage hat einen Standard. Für einen ersten Versuch drücke Enter, außer bei Home Assistant, falls du es jetzt verbinden willst. Der Assistent testet deine Antworten und warnt bei Problemen, blockiert aber nie. Mit `Esc` gehst du zurück. [Alle Fragen](../installation/installer-questions.md) erklärt, was jede tut.

   Antworte mit ja, wenn er fragt, ob Marshal gestartet werden soll.

3. **Warten**

   Der Installer lädt Images und Modelle, startet Marshal, wartet bis es gesund ist, testet jeden Link und prüft Modelle und Dienste. Am Ende gibt er „Marshal is running.“ mit Links aus.

4. **Admin-Konto erstellen**

   Öffne den ersten Link der Zusammenfassung. Er enthält den einmaligen Setup-Code bereits. Dein Browser warnt einmal vor dem Zertifikat: Marshal hat es selbst erstellt (die [Sicherheitshinweise](../concepts/security-model.md#der-installer-und-die-erste-anmeldung) erklären, warum das in deinem Netzwerk sicher ist). Akzeptiere es und gib dann einen Benutzernamen, einen Anzeigenamen und ein Passwort mit mindestens 12 Zeichen ein.

   Code verloren? Führe `docker compose exec marshal marshal setup-code` im Installationsordner aus.
:::

## Prüfen, ob es funktioniert

Öffne den **Chat** und sende eine Nachricht. Eine Antwort heißt: Das Modell funktioniert. Funktioniert etwas noch nicht, nennen die letzten Zeilen des Installers es samt Lösung; er endet dann mit `2`.

```sh
cd marshal
docker compose exec marshal marshal check
```

## Fehlerbehebung

- Der Container beendet sich: `docker compose logs marshal` listet jedes Konfigurationsproblem mit Datei und Schlüssel. Siehe [Fehlerbehebung](../guides/troubleshooting.md).
- Antworten schlagen fehl oder kommen nie: Vielleicht werden die Modelle noch geladen. Starte den Installer im Ordner erneut; er lädt nur, was fehlt.
- Der Browser sagt, Marshal müsse über HTTPS geöffnet werden: Du hast `http://...:8080` benutzt. Nimm den HTTPS-Link der Zusammenfassung (Port 8443).
- Der Assistent meldet `Could not set the owner of secrets/...`: Führe den `sudo chown`-Befehl aus, den er ausgibt.

## Weiter

::: cards
- [Home Assistant verbinden](connect-home-assistant.md)
- [Die Fragen des Installers](../installation/installer-questions.md)
- [Nächste Schritte](next-steps.md)
:::
