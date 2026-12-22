namespace Marshal.Api.Cli.Setup;

/// <summary>What the wizard learned. Secret values are only kept here, by secret name, until they are written to <c>secrets/</c>.</summary>
internal sealed record SetupAnswers
{
    public string Language { get; init; } = "en";

    /// <summary><c>ollama</c>, <c>anthropic</c> or <c>openai-compatible</c>.</summary>
    public string Provider { get; init; } = "ollama";

    /// <summary>The model server's URL; empty for Anthropic.</summary>
    public string ModelEndpoint { get; init; } = "";

    public string FastModel { get; init; } = "";

    public string StandardModel { get; init; } = "";

    /// <summary><c>ollama</c> or <c>openai-compatible</c> (Anthropic has no embeddings).</summary>
    public string EmbeddingProvider { get; init; } = "ollama";

    public string EmbeddingEndpoint { get; init; } = "";

    public string EmbeddingModel { get; init; } = "";

    /// <summary>Empty when Home Assistant is not configured.</summary>
    public string HaUrl { get; init; } = "";

    /// <summary>Host name only, empty when Marshal is not published under a domain.</summary>
    public string PublicDomain { get; init; } = "";

    public IReadOnlyList<string> TrustedProxies { get; init; } = [];

    /// <summary><c>local</c> or <c>oidc</c>.</summary>
    public string LoginProvider { get; init; } = "local";

    public string OidcAuthority { get; init; } = "";

    public string OidcClientId { get; init; } = "";

    public string OidcAdminGroup { get; init; } = "";

    public bool Demo { get; init; }

    /// <summary>Empty when web search is not configured.</summary>
    public string SearxngUrl { get; init; } = "";

    /// <summary>Secret values by secret name (<c>ha_token</c>, <c>anthropic_key</c>, <c>openai_key</c>, <c>oidc_client</c>).</summary>
    public IReadOnlyDictionary<string, string> Secrets { get; init; } = new Dictionary<string, string>();
}
