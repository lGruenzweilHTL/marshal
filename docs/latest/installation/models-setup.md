---
icon: fa-solid fa-microchip
order: 30
description: "Configure chat models for the fast and standard tiers, an optional advisor, and the embedding model."
---

# Models setup

Configure chat models for the fast and standard tiers, an optional advisor, and the embedding model.

## What the installer does

`install.sh` asks for the provider and the two tier models and writes this configuration for you ([the questions](installer-questions.md#4-models)). With Ollama in the install it also downloads each model with `ollama pull` and shows the progress, before it starts Marshal. It then runs [`marshal check`](../reference/cli.md#marshal-check), which sends one short request to every model and one embedding.

- **With an NVIDIA GPU** (Docker has the `nvidia` runtime) the Ollama container uses it.
- **Without one** the models run on the CPU: replies are slow and voice answers can take a minute. The installer warns and lets you go back to choose a smaller model or a cloud provider.
- **Anthropic** has no embeddings. The installer then asks where the memory model runs: the bundled Ollama (`bge-m3`) or another server. Memory needs one.
- **A model server on the host** (`localhost` in the answer) is changed to `host.docker.internal`. The server must listen on an address the container can reach, not only on `127.0.0.1`.

Change models later by running the installer again or by editing `marshal.yaml` as below.

## Before you start

- A model server: Ollama, an OpenAI-compatible server, or an Anthropic API key.
- Decide which tiers you need. Models are keyed by a name of your choice under `models`.

## How tiers are used

| Tier | Used for |
|---|---|
| `fast` | Voice turns, the confirmation judge, memory summaries |
| `standard` | Text turns (web chat, background tasks) |
| `advisor` | The `agent.ask_advisor` tool; hidden in voice turns and when no advisor model is configured |

An agent template can pick a tier. Vision calls (printer cameras, artifact inspection) need a model with `vision: true` in the tier and fall back to `standard`.

## Keys per model

| Key | Type | Default | Description |
|---|---|---|---|
| `tier` | `fast`, `standard`, `advisor` | none | Required |
| `provider` | string | none | `ollama`, `openai-compatible` or `anthropic` |
| `model` | string | none | Provider model name |
| `endpoint` | URL | Ollama: `http://localhost:11434` | Server URL. Required for `openai-compatible` |
| `apiKeySecret` | secret name | none | Required for `anthropic` |
| `vision` | boolean | `false` | Model accepts images |
| `tools` | boolean | `true` | Model supports tool calls |
| `contextLength` | integer | `8192` | Must be positive. Sent to Ollama as `num_ctx` |
| `maxOutputTokens` | integer | none (Anthropic: `16000`) | Most tokens a reply may have. A reply that ends at the limit is marked as cut off |
| `reasoning` | `off`, `low`, `medium`, `high` | `off` | Reasoning effort for text turns and background tasks; voice turns never reason |
| `price` | object | none | `inputPerMTok`, `outputPerMTok`, `cachedPerMTok`; without it the cost is 0 |

## Providers

::: tabs
== Ollama

```yaml
models:
  fast:
    tier: fast
    provider: ollama
    model: "qwen3:8b"
    endpoint: "http://ollama:11434"
    contextLength: 32768
  standard:
    tier: standard
    provider: ollama
    model: "qwen3:30b"
    endpoint: "http://ollama:11434"
    contextLength: 32768
```

The installer pulls each model. By hand: `docker compose exec ollama ollama pull qwen3:30b`. Set `contextLength` to what the model server actually uses.

== OpenAI-compatible servers

For llama.cpp `llama-server`, vLLM or LM Studio:

```yaml
models:
  local:
    tier: standard
    provider: openai-compatible
    model: "qwen3"
    endpoint: "http://llama:8080/v1"
    # apiKeySecret: llama_key
```

== Anthropic

```yaml
models:
  advisor:
    tier: advisor
    provider: anthropic
    model: claude-sonnet-5-5
    apiKeySecret: anthropic_key
    contextLength: 200000
    vision: true
    price: { inputPerMTok: 2, outputPerMTok: 10, cachedPerMTok: 0.1 }
```

Provide the key as the Docker secret file `/run/secrets/anthropic_key` or the variable `MARSHAL_SECRET_ANTHROPIC_KEY`. Startup fails when the secret does not resolve. Limit advisor use with `agent.advisor.maxCallsPerRun` and `agent.advisor.dailyCostCap`.
:::

## Reasoning

Thinking models can show their reasoning in the web chat. Set `reasoning` on the model:

```yaml
models:
  standard:
    tier: standard
    provider: ollama
    model: "qwen3:30b"
    reasoning: medium
```

Text turns and background task runs then ask for reasoning at that effort. Voice turns never do, because of the voice latency cap. Reasoning tokens count as output tokens, so a higher effort costs more and makes replies slower. Which providers and models support it: [reasoning support](../configuration/marshal-yaml/models.md#reasoning-support).

## Embeddings

```yaml
embedding:
  provider: ollama        # ollama or openai-compatible
  model: "bge-m3"
  endpoint: "http://ollama:11434"
```

Use a multilingual model (`bge-m3`, `multilingual-e5`, `nomic-embed-text-v2`). `endpoint` is required for `openai-compatible`; `apiKeySecret` is optional. Anthropic offers no embeddings. Changing the model re-embeds all memory at the next start.

## Check that it works

Run `docker compose exec marshal marshal check` to test every model and the embedding. Restart Marshal after changing models. Validation errors name the key, for example `models.fast.provider must be one of ollama, openai-compatible, anthropic.` Send a chat message; the run view shows the model and cost.

## Related

::: cards
- [`models`](../configuration/marshal-yaml/models.md)
- [`embedding`](../configuration/marshal-yaml/embedding.md)
- [Agent templates](../guides/agent-templates.md)
:::
