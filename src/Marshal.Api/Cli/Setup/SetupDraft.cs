using Marshal.Api.Cli.Setup.Services;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// What the wizard has learned so far. Steps fill it in, going back shows the earlier answer as the default, and the renderer
/// writes the files from it. Secret values are only kept here, by secret name, until they are written to <c>secrets/</c>.
/// A step that does not apply to the final answers clears its part (<see cref="ISetupStep.Clear"/>), so nothing of it is written.
/// </summary>
internal sealed record SetupDraft
{
    /// <summary>True when the draft was read from an install (<see cref="SetupStateReader"/>): the wizard then asks what a fresh install settles by itself.</summary>
    public bool FromInstall { get; set; }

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

    /// <summary>Where the memory model runs: <c>same</c> (the chat server), <c>bundled</c> (the Ollama of this install) or <c>other</c>.</summary>
    public string EmbeddingSource { get; set; } = "";

    /// <summary>The models the chat server listed (empty when it lists none or was not asked).</summary>
    public IReadOnlyList<string> FoundChatModels { get; set; } = [];

    /// <summary>The models the embedding server listed.</summary>
    public IReadOnlyList<string> FoundEmbeddingModels { get; set; } = [];

    /// <summary>True when the Ollama service of <c>compose.yaml</c> gets the NVIDIA GPU.</summary>
    public bool OllamaGpu { get; set; }

    /// <summary>Empty when Home Assistant is not configured.</summary>
    public string HaUrl { get; set; } = "";

    // ---- How Marshal is reached: the answers of the reach step ...

    /// <summary><c>lan</c> (Marshal's own certificate), <c>domain</c> (the bundled Caddy) or <c>proxy</c> (an existing reverse proxy).</summary>
    public string Reach { get; set; } = "lan";

    /// <summary>The LAN address browsers use (<c>lan</c>); empty when unknown.</summary>
    public string HostAddress { get; set; } = "";

    /// <summary>The domain (<c>domain</c>), or the domain or URL browsers use (<c>proxy</c>), as typed.</summary>
    public string PublicDomain { get; set; } = "";

    /// <summary><c>host</c>, <c>container</c> or <c>machine</c> (<c>proxy</c>).</summary>
    public string ProxyLocation { get; set; } = "";

    /// <summary>The Docker network of a proxy in a container.</summary>
    public string ProxyNetwork { get; set; } = "";

    /// <summary>The subnet of that network when the host facts do not know it.</summary>
    public string ProxySubnet { get; set; } = "";

    /// <summary>The addresses or networks of a proxy on another machine, comma separated.</summary>
    public string ProxyAddress { get; set; } = "";

    // ---- ... and what follows from them, which the files are written from.

    /// <summary>The host port of Marshal's plain HTTP for clients with a token (Home Assistant); the container's is always 8080.</summary>
    public int HttpPort { get; set; } = 8080;

    /// <summary>The host port that serves Marshal's own HTTPS (<c>lan</c>); the container's is always 8443.</summary>
    public int HttpsPort { get; set; } = 8443;

    public bool LocalCertificate { get; set; }

    /// <summary>The names and addresses of Marshal's own certificate.</summary>
    public IReadOnlyList<string> LocalNames { get; set; } = [];

    /// <summary>The domain the bundled Caddy serves; empty without it.</summary>
    public string CaddyDomain { get; set; } = "";

    /// <summary>The fixed address of Caddy in the pinned network.</summary>
    public string CaddyAddress { get; set; } = "";

    /// <summary>The subnet pinned for the compose network; empty when none is pinned.</summary>
    public string PinnedSubnet { get; set; } = "";

    /// <summary>The existing Docker network that a proxy in a container is in; Marshal joins it.</summary>
    public string ExternalNetwork { get; set; } = "";

    public IReadOnlyList<string> TrustedProxies { get; set; } = [];

    /// <summary>The address browsers open; always set. Empty only for a draft that was not built by the wizard.</summary>
    public string PublicUrl { get; set; } = "";

    /// <summary>The name passkeys are bound to: a real host name of the domain or proxy URL, otherwise empty.</summary>
    public string ServerDomain { get; set; } = "";

    /// <summary>The path Marshal is served under behind a proxy (<c>/marshal</c>), empty for the root.</summary>
    public string PathBase { get; set; } = "";

    /// <summary>The host's time zone (used when Home Assistant gives none).</summary>
    public string HostTimeZone { get; set; } = "";

    /// <summary>The time zone an existing install is set to. It stays: only the operator changes it.</summary>
    public string InstalledTimeZone { get; set; } = "";

    /// <summary>The answers of the install that is changed (null for a new one), to tell which answers are different.</summary>
    public SetupDraft? Installed { get; set; }

    /// <summary>True when Marshal is reached the way it is installed, so what was worked out from those answers (and tuned since) stays.</summary>
    public bool ReachIsInstalled => Installed is { } old
        && (Reach, HostAddress, HttpsPort, PublicDomain) == (old.Reach, old.HostAddress, old.HttpsPort, old.PublicDomain)
        && (ProxyLocation, ProxyNetwork, ProxySubnet, ProxyAddress) == (old.ProxyLocation, old.ProxyNetwork, old.ProxySubnet, old.ProxyAddress)
        && (Reach != "lan" || (old.LocalCertificate && old.LocalNames.Count > 0));

    public bool Demo { get; set; }

    /// <summary>True when admins may change the configuration in the web UI: <c>config/</c> is writable for Marshal.</summary>
    public bool ConfigEditor { get; set; } = true;

    /// <summary>The host user's primary group (0 when unknown or an install as root): <c>config/</c> belongs to it and Marshal gets it as an added group.</summary>
    public int HostGid { get; set; }

    /// <summary>The group of <c>config/</c>: the host user's group, or Marshal's own (1654).</summary>
    public int ConfigGroup => HostGid > 0 ? HostGid : ImageUser.Fallback.Gid;

    /// <summary>True when Marshal needs the host user's group as an added group (<c>group_add</c>) to write <c>config/</c>.</summary>
    public bool NeedsGroupAdd => ConfigEditor && ConfigGroup != ImageUser.Fallback.Gid;

    /// <summary>The ids of the services the operator ticked in "Connect more services?", in the order of the list.</summary>
    public List<string> Services { get; set; } = [];

    /// <summary>The answers for each ticked service (and for single sign-on, the login provider).</summary>
    public Dictionary<string, ServiceAnswers> ServiceData { get; set; } = [];

    /// <summary>The answers of a service, created empty on first use.</summary>
    public ServiceAnswers Data(string serviceId)
    {
        if (!ServiceData.TryGetValue(serviceId, out ServiceAnswers? data))
            ServiceData[serviceId] = data = new ServiceAnswers();
        return data;
    }

    /// <summary>Home Assistant's time zone, read by the test of its address (empty when not read).</summary>
    public string HaTimeZone { get; set; } = "";

    /// <summary>True when the embedding server is the chat server, so its API key is the same secret.</summary>
    public bool EmbeddingUsesChatKey { get; set; }

    /// <summary>True when an address points to the host (<c>host.docker.internal</c>): <c>compose.yaml</c> then maps that name to the host.</summary>
    public bool UsesHostGateway => new[] { HaUrl, ModelEndpoint, EmbeddingEndpoint }.Concat(ServiceUrls())
        .Any(url => Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Host == LocalAddressRewriter.HostName);

    // Every address a ticked service was given, items included.
    private IEnumerable<string> ServiceUrls() => Services.Where(ServiceData.ContainsKey).SelectMany(id => Flatten(ServiceData[id])).Where(pair => pair.Key.EndsWith("Url", StringComparison.Ordinal) || pair.Key == "url").Select(pair => pair.Value);

    private static IEnumerable<KeyValuePair<string, string>> Flatten(ServiceAnswers answers) => answers.Values.Concat(answers.Items.SelectMany(Flatten));

    /// <summary>The results of the tests of answers by their key, so an answer is tested once however often the operator comes back to it.</summary>
    public Dictionary<string, ProbeResult> Probed { get; set; } = [];

    /// <summary>Secret values by secret name (<c>ha_token</c>, <c>anthropic_key</c>, <c>openai_key</c>, <c>embedding_key</c>, <c>oidc_client</c>).</summary>
    public Dictionary<string, string> Secrets { get; set; } = [];
}
