---
icon: fa-solid fa-clipboard-check
order: 20
description: "What you need before you install Marshal."
---

# Requirements

What you need before you install Marshal.

## Host

| Item | Requirement |
|---|---|
| Operating system | Linux host with Docker Engine and the Compose plugin (`docker compose`). `install.sh` also contains code for macOS, but we have not tested it there |
| Architecture | amd64. The published image has no other architecture |
| User | Your own user in the `docker` group. The installer refuses to run as root unless you pass `--allow-root` |
| Image | The published image `ghcr.io/lgruenzweilhtl/marshal`; no clone of the repository is needed. Building from source is optional and needs about 4 vCPUs and 8 GB RAM |
| Ports | `8080` for plain HTTP (Home Assistant and other clients with a token). `8443` for HTTPS when Marshal serves it itself. `80` and `443` when the installer adds Caddy for a domain. The installer checks them and asks for another port when one is taken |
| Storage | Space for `/data` and for the models. The default Ollama models are a download of about 26 GB. Artifacts default to a quota of 5120 MB per user (`artifacts.quotaMb`) |

## Language models

Marshal needs a chat model and an embedding model. You can run them locally or use a cloud model. The installer asks and downloads local models for you ([models setup](../installation/models-setup.md)).

- Chat models: Ollama, an OpenAI-compatible server (llama.cpp `llama-server`, vLLM, LM Studio) or the Anthropic API.
- Embedding model: required. Use a multilingual one such as `bge-m3`, otherwise a German question misses an English memory. Anthropic offers no embeddings, so the installer asks where they come from.
- An NVIDIA GPU is optional but strongly recommended for local models. The installer finds it when Docker has the `nvidia` runtime (NVIDIA Container Toolkit) and then lets Ollama use it. Without one the default models run on the CPU and answer slowly. AMD and Intel GPUs are not set up by the installer.

## HTTPS

Browser sessions require HTTPS. Marshal refuses the first-run setup and every state-changing browser request over plain HTTP with the `auth.https_required` problem. The installer sets HTTPS up for you in one of three ways: Marshal's own certificate on your network, the bundled Caddy for a domain, or your existing reverse proxy. See [the installer's questions](../installation/installer-questions.md#5-how-you-open-marshal). Machine clients with an API token, such as Home Assistant, use plain HTTP on port 8080 on a trusted network.

## Home Assistant

- Home Assistant 2026.9.0 or newer (the minimum in `hacs.json` of the [`marshal-ha`](https://github.com/lGruenzweilHTL/marshal-ha) repository).
- A long-lived access token of an administrator user if you want Marshal to read and control your home (`ha.tokenSecret`).
- The **Model Context Protocol** integration in Home Assistant (older versions: **Model Context Protocol Server**) for home control by the model.
- For voice: an Assist pipeline with speech-to-text and text-to-speech.

## Related

::: cards
- [Quick start](quick-start.md)
- [Supported versions](../reference/supported-versions.md)
:::
