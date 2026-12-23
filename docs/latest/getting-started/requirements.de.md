---
icon: fa-solid fa-clipboard-check
order: 20
description: "Was du brauchst, bevor du Marshal installierst."
---

# Voraussetzungen

Was du brauchst, bevor du Marshal installierst.

## Host

| Punkt | Voraussetzung |
|---|---|
| Betriebssystem | Linux-Host mit Docker Engine und dem Compose-Plugin (`docker compose`). `install.sh` enthält auch Code für macOS, den wir dort aber nicht getestet haben |
| Architektur | amd64. Das veröffentlichte Image hat keine andere Architektur |
| Benutzer | Dein eigener Benutzer in der Gruppe `docker`. Der Installer läuft nicht als root, außer du gibst `--allow-root` an |
| Image | Das veröffentlichte Image `ghcr.io/lgruenzweilhtl/marshal`; ein Klon des Repositorys ist nicht nötig. Selbst bauen ist optional und braucht etwa 4 vCPUs und 8 GB RAM |
| Ports | `8080` für unverschlüsseltes HTTP (Home Assistant und andere Clients mit Token). `8443` für HTTPS, wenn Marshal es selbst anbietet. `80` und `443`, wenn der Installer für eine Domain Caddy hinzufügt. Der Installer prüft sie und fragt nach einem anderen Port, wenn einer belegt ist |
| Speicher | Platz für `/data` und für die Modelle. Die Ollama-Standardmodelle sind ein Download von etwa 26 GB. Artefakte haben standardmäßig ein Kontingent von 5120 MB pro Benutzer (`artifacts.quotaMb`) |

## Sprachmodelle

Marshal braucht ein Chat-Modell und ein Embedding-Modell. Du kannst sie lokal betreiben oder ein Cloud-Modell nutzen. Der Installer fragt und lädt lokale Modelle für dich ([Modelle einrichten](../installation/models-setup.md)).

- Chat-Modelle: Ollama, ein OpenAI-kompatibler Server (llama.cpp `llama-server`, vLLM, LM Studio) oder die Anthropic-API.
- Embedding-Modell: Pflicht. Nimm ein mehrsprachiges wie `bge-m3`, sonst findet eine deutsche Frage ein englisches Gedächtnis nicht. Anthropic bietet keine Embeddings, deshalb fragt der Installer, woher sie kommen.
- Eine NVIDIA-GPU ist optional, für lokale Modelle aber dringend empfohlen. Der Installer erkennt sie, wenn Docker die `nvidia`-Runtime hat (NVIDIA Container Toolkit), und lässt Ollama sie nutzen. Ohne GPU laufen die Standardmodelle auf der CPU und antworten langsam. AMD- und Intel-GPUs richtet der Installer nicht ein.

## HTTPS

Browser-Sitzungen brauchen HTTPS. Marshal lehnt die Ersteinrichtung und jede zustandsändernde Browser-Anfrage über unverschlüsseltes HTTP mit dem Problem `auth.https_required` ab. Der Installer richtet HTTPS auf drei Wegen für dich ein: Marshals eigenes Zertifikat im Netzwerk, der mitgelieferte Caddy für eine Domain oder dein vorhandener Reverse Proxy. Siehe [die Fragen des Installers](../installation/installer-questions.md#5-wie-du-marshal-öffnest). Maschinen-Clients mit API-Token, etwa Home Assistant, nutzen in einem vertrauenswürdigen Netzwerk unverschlüsseltes HTTP auf Port 8080.

## Home Assistant

- Home Assistant 2026.9.0 oder neuer (das Minimum in `hacs.json` im Repository [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha)).
- Ein langlebiges Zugriffstoken eines Administrators, wenn Marshal dein Zuhause lesen und steuern soll (`ha.tokenSecret`).
- Die Integration **Model Context Protocol** in Home Assistant (ältere Versionen: **Model Context Protocol Server**) für die Heimsteuerung durch das Modell.
- Für Sprache: eine Assist-Pipeline mit Speech-to-Text und Text-to-Speech.

## Verwandte Seiten

::: cards
- [Schnellstart](quick-start.md)
- [Unterstützte Versionen](../reference/supported-versions.md)
:::
