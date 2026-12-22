using Marshal.Api.Cli.Setup;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>
/// The text of <c>compose.yaml</c> as <c>marshal init</c> 0.2.0 wrote it: the files below come from running the 0.2.0 image
/// (<c>ghcr.io/lgruenzweilhtl/marshal:0.2.0 init --non-interactive</c>). The upgrade and the change of settings recognize an
/// unedited file by rendering it again with this template.
/// </summary>
public sealed class LegacyComposeTests
{
    private const string Ollama = """
        # Written by `marshal init` for Marshal 0.2.0. Marshal and its data volume, with the secrets in ./secrets as Docker secrets
        # (files, never part of ./config). Update with ./update.sh; to pin another version change the image tag.
        services:
          marshal:
            image: ghcr.io/lgruenzweilhtl/marshal:0.2.0
            restart: unless-stopped
            ports:
              - "8080:8080"
            volumes:
              # ro: the config editor in the web UI is read-only. rw enables it; edit the files from outside with `ro` if you prefer.
              - ./config:/config:ro
              - marshal-data:/data
            depends_on:
              - ollama

          ollama:
            image: ollama/ollama:latest
            restart: unless-stopped
            volumes:
              - ollama-models:/root/.ollama
            # With an NVIDIA GPU add:
            # deploy:
            #   resources:
            #     reservations:
            #       devices:
            #         - driver: nvidia
            #           count: all
            #           capabilities: [gpu]

        volumes:
          marshal-data:
          ollama-models:
        """;

    private const string AnthropicWithHomeAssistant = """
        # Written by `marshal init` for Marshal 0.2.0. Marshal and its data volume, with the secrets in ./secrets as Docker secrets
        # (files, never part of ./config). Update with ./update.sh; to pin another version change the image tag.
        services:
          marshal:
            image: ghcr.io/lgruenzweilhtl/marshal:0.2.0
            restart: unless-stopped
            ports:
              - "8080:8080"
            volumes:
              # ro: the config editor in the web UI is read-only. rw enables it; edit the files from outside with `ro` if you prefer.
              - ./config:/config:ro
              - marshal-data:/data
            secrets:
              - anthropic_key
              - ha_token
            depends_on:
              - ollama

          ollama:
            image: ollama/ollama:latest
            restart: unless-stopped
            volumes:
              - ollama-models:/root/.ollama
            # With an NVIDIA GPU add:
            # deploy:
            #   resources:
            #     reservations:
            #       devices:
            #         - driver: nvidia
            #           count: all
            #           capabilities: [gpu]

        secrets:
          anthropic_key:
            file: ./secrets/anthropic_key
          ha_token:
            file: ./secrets/ha_token

        volumes:
          marshal-data:
          ollama-models:
        """;

    [Fact]
    public void Compose020_MatchesTheFileOfRelease020_WithTheBundledOllama()
    {
        var draft = new SetupDraft { ModelEndpoint = "http://ollama:11434", EmbeddingEndpoint = "http://ollama:11434" };

        Assert.Equal(Ollama + "\n", ComposeRenderer.Compose020(draft, "0.2.0"));
    }

    [Fact]
    public void Compose020_MatchesTheFileOfRelease020_WithSecrets()
    {
        var draft = new SetupDraft { Provider = "anthropic", EmbeddingEndpoint = "http://ollama:11434" };
        draft.Secrets["ha_token"] = "x";
        draft.Secrets["anthropic_key"] = "y";

        Assert.Equal(AnthropicWithHomeAssistant + "\n", ComposeRenderer.Compose020(draft, "0.2.0"));
    }

    [Theory]
    [InlineData("0.2.0", true)]
    [InlineData("0.1.0", true)]
    [InlineData("0.3.0", false)]
    [InlineData("1.0.0", false)]
    [InlineData("0.2.5-rc.1", true)]
    public void ComposeOf_PicksTheTemplateOfTheVersionThatWroteTheFile(string tag, bool legacy)
    {
        var draft = new SetupDraft { ModelEndpoint = "http://ollama:11434", EmbeddingEndpoint = "http://ollama:11434" };

        Assert.Equal(legacy ? ComposeRenderer.Compose020(draft, tag) : ComposeRenderer.Compose(draft, tag), ComposeRenderer.ComposeOf(tag, draft));
    }
}
