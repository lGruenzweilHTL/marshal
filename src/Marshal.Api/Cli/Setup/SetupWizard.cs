using System.Text.RegularExpressions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Hosting;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The questions of <c>marshal init</c>, in order: language, model provider with endpoint, key and model names, Home Assistant,
/// public domain and trusted proxies, login provider, demo mode and optional integrations. Every answer is checked as it is given
/// (through the question's validator, which the prompter applies); the result only holds valid values.
/// </summary>
internal sealed partial class SetupWizard(ISetupPrompter prompter)
{
    public const string AnthropicKey = "anthropic_key";
    public const string OpenAiKey = "openai_key";
    public const string HaToken = "ha_token";
    public const string OidcClient = "oidc_client";

    /// <summary>The ids of the questions that take a text, choice or yes/no answer (the keys of an answers file, the options of <c>--non-interactive</c>).</summary>
    public static readonly IReadOnlyList<string> AnswerIds =
    [
        "language", "provider", "modelEndpoint", "fastModel", "standardModel", "embeddingEndpoint", "embeddingModel", "haUrl",
        "publicDomain", "trustedProxies", "loginProvider", "oidcAuthority", "oidcClientId", "oidcAdminGroup", "demo", "searxngUrl",
    ];

    /// <summary>The names of the secrets the wizard can ask for; their values are never taken from options.</summary>
    public static readonly IReadOnlyList<string> SecretNames = [AnthropicKey, OpenAiKey, HaToken, OidcClient];

    public const string OllamaEndpoint = "http://ollama:11434";

    private static readonly SetupChoice[] _languages = [new("en", "English"), new("de", "Deutsch")];
    private static readonly SetupChoice[] _providers = [new("ollama", "Ollama"), new("anthropic", "Anthropic"), new("openai-compatible", "OpenAI-compatible server (llama.cpp, vLLM, LM Studio)")];
    private static readonly SetupChoice[] _logins = [new("local", "Local account (passkey and password)"), new("oidc", "Single sign-on (OpenID Connect)")];

    public SetupAnswers Run()
    {
        var secrets = new Dictionary<string, string>();
        string language = prompter.Ask(new SetupQuestion("language", "Language") { Choices = _languages, Default = "en" });

        // Model provider
        string provider = prompter.Ask(new SetupQuestion("provider", "Model provider") { Choices = _providers, Default = "ollama" });
        string endpoint = "";
        if (provider != "anthropic")
        {
            endpoint = prompter.Ask(new SetupQuestion("modelEndpoint", provider == "ollama" ? "Ollama URL" : "Server URL")
            {
                Default = provider == "ollama" ? OllamaEndpoint : "",
                Required = true,
                Hint = provider == "ollama" ? "the default starts an Ollama container next to Marshal" : "for example http://llama:8080/v1",
                Validate = ValidateUrl,
            });
        }

        string keyName = provider == "anthropic" ? AnthropicKey : OpenAiKey;
        if (provider != "ollama")
        {
            string key = prompter.AskSecret(keyName, provider == "anthropic" ? "Anthropic API key" : "API key of the server (empty if it needs none)", required: provider == "anthropic");
            if (key.Length > 0)
                secrets[keyName] = key;
        }

        string fast = prompter.Ask(new SetupQuestion("fastModel", "Fast model (short answers, voice)") { Default = provider == "anthropic" ? "claude-haiku-5-5" : provider == "ollama" ? "qwen3:8b" : "qwen3", Required = true, Validate = ValidateModelName });
        string standard = prompter.Ask(new SetupQuestion("standardModel", "Standard model (everything else)") { Default = provider == "anthropic" ? "claude-sonnet-5-5" : provider == "ollama" ? "qwen3:30b" : "qwen3", Required = true, Validate = ValidateModelName });

        string embeddingProvider = provider == "openai-compatible" ? "openai-compatible" : "ollama";
        string embeddingEndpoint = endpoint;
        if (provider == "anthropic")
        {
            embeddingEndpoint = prompter.Ask(new SetupQuestion("embeddingEndpoint", "Ollama URL for the embedding model") { Default = OllamaEndpoint, Required = true, Hint = "Anthropic has no embeddings; memory uses a multilingual model on Ollama", Validate = ValidateUrl });
        }

        string embeddingModel = prompter.Ask(new SetupQuestion("embeddingModel", "Embedding model (multilingual)") { Default = "bge-m3", Required = true, Validate = ValidateModelName });

        // Home Assistant
        string haUrl = prompter.Ask(new SetupQuestion("haUrl", "Home Assistant URL") { Hint = "empty to skip", Validate = ValidateUrl });
        if (haUrl.Length > 0)
            secrets[HaToken] = prompter.AskSecret(HaToken, "Home Assistant long-lived access token", required: true);

        // Where Marshal is reached
        string domain = prompter.Ask(new SetupQuestion("publicDomain", "Public domain of Marshal") { Hint = "for example marshal.example.com; empty if you only use it on the LAN", Validate = ValidateDomain });
        IReadOnlyList<string> proxies = [];
        if (domain.Length > 0)
        {
            string list = prompter.Ask(new SetupQuestion("trustedProxies", "Trusted reverse proxies") { Hint = "addresses or CIDR networks, comma separated; empty if none", Validate = ValidateProxies });
            proxies = SplitList(list);
        }

        // Login
        string login = prompter.Ask(new SetupQuestion("loginProvider", "Login") { Choices = _logins, Default = "local" });
        string authority = "", clientId = "", adminGroup = "";
        if (login == "oidc")
        {
            authority = prompter.Ask(new SetupQuestion("oidcAuthority", "OpenID Connect issuer URL") { Required = true, Hint = "for example https://auth.example.com/application/o/marshal/", Validate = ValidateUrl });
            clientId = prompter.Ask(new SetupQuestion("oidcClientId", "Client id") { Default = "marshal", Required = true });
            secrets[OidcClient] = prompter.AskSecret(OidcClient, "Client secret", required: true);
            adminGroup = prompter.Ask(new SetupQuestion("oidcAdminGroup", "Group whose members are administrators") { Default = "marshal-admins", Required = true });
        }

        // Demo and integrations
        bool demo = prompter.Confirm("demo", "Demo mode (simulated devices and sample data)?", defaultValue: false);
        string searxng = prompter.Ask(new SetupQuestion("searxngUrl", "SearXNG URL for web search") { Hint = "empty to skip", Validate = ValidateUrl });

        return new SetupAnswers
        {
            Language = language,
            Provider = provider,
            ModelEndpoint = endpoint,
            FastModel = fast,
            StandardModel = standard,
            EmbeddingProvider = embeddingProvider,
            EmbeddingEndpoint = embeddingEndpoint,
            EmbeddingModel = embeddingModel,
            HaUrl = haUrl,
            PublicDomain = domain,
            TrustedProxies = proxies,
            LoginProvider = login,
            OidcAuthority = authority,
            OidcClientId = clientId,
            OidcAdminGroup = adminGroup,
            Demo = demo,
            SearxngUrl = searxng,
            Secrets = secrets,
        };
    }

    /// <summary>Splits a comma separated answer into trimmed, non-empty entries.</summary>
    public static IReadOnlyList<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string? ValidateUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host)
            ? null
            : "Enter a URL that starts with http:// or https://.";

    private static string? ValidateModelName(string value) =>
        ModelName().IsMatch(value) ? null : "A model name has no spaces, for example qwen3:8b.";

    private static string? ValidateDomain(string value) =>
        Domain().IsMatch(value) ? null : "Enter a host name without http:// or a path, for example marshal.example.com.";

    private static string? ValidateProxies(string value)
    {
        foreach (string entry in SplitList(value))
        {
            if (!HttpOptionsValidator.TryParse(entry, out _, out _))
                return $"{entry} is not an IP address or a CIDR network such as 10.0.0.0/8.";
        }

        return null;
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/@+-]*$")]
    private static partial Regex ModelName();

    [GeneratedRegex(@"^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,}$|^localhost$")]
    private static partial Regex Domain();
}
