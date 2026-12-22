namespace Marshal.Api.Cli.Setup;

/// <summary>
/// What the wizard has learned so far. Steps fill it in, going back shows the earlier answer as the default, and the renderer
/// writes the files from it. Secret values are only kept here, by secret name, until they are written to <c>secrets/</c>.
/// A step that does not apply to the final answers clears its part (<see cref="ISetupStep.Clear"/>), so nothing of it is written.
/// </summary>
internal sealed record SetupDraft
{
    public string Language { get; set; } = "en";

    /// <summary><c>ollama</c>, <c>anthropic</c> or <c>openai-compatible</c>.</summary>
    public string Provider { get; set; } = "ollama";

    /// <summary>The model server's URL; empty for Anthropic.</summary>
    public string ModelEndpoint { get; set; } = "";

    public string FastModel { get; set; } = "";

    public string StandardModel { get; set; } = "";

    /// <summary><c>ollama</c> or <c>openai-compatible</c> (Anthropic has no embeddings).</summary>
    public string EmbeddingProvider { get; set; } = "ollama";

    public string EmbeddingEndpoint { get; set; } = "";

    public string EmbeddingModel { get; set; } = "";

    /// <summary>Empty when Home Assistant is not configured.</summary>
    public string HaUrl { get; set; } = "";

    /// <summary>Host name only, empty when Marshal is not published under a domain.</summary>
    public string PublicDomain { get; set; } = "";

    public IReadOnlyList<string> TrustedProxies { get; set; } = [];

    /// <summary><c>local</c> or <c>oidc</c>.</summary>
    public string LoginProvider { get; set; } = "local";

    public string OidcAuthority { get; set; } = "";

    public string OidcClientId { get; set; } = "";

    public string OidcAdminGroup { get; set; } = "";

    public bool Demo { get; set; }

    /// <summary>Empty when web search is not configured.</summary>
    public string SearxngUrl { get; set; } = "";

    /// <summary>Home Assistant's time zone, read by the test of its address (empty when not read).</summary>
    public string HaTimeZone { get; set; } = "";

    /// <summary>True when the embedding server is the chat server, so its API key is the same secret.</summary>
    public bool EmbeddingUsesChatKey { get; set; }

    /// <summary>True when an address points to the host (<c>host.docker.internal</c>): <c>compose.yaml</c> then maps that name to the host.</summary>
    public bool UsesHostGateway => new[] { HaUrl, ModelEndpoint, EmbeddingEndpoint, SearxngUrl }
        .Any(url => Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Host == LocalAddressRewriter.HostName);

    /// <summary>The results of the tests of answers by their key, so an answer is tested once however often the operator comes back to it.</summary>
    public Dictionary<string, ProbeResult> Probed { get; set; } = [];

    /// <summary>Secret values by secret name (<c>ha_token</c>, <c>anthropic_key</c>, <c>openai_key</c>, <c>embedding_key</c>, <c>oidc_client</c>).</summary>
    public Dictionary<string, string> Secrets { get; set; } = [];
}
