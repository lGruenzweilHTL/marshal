using System.Globalization;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>
/// The model provider with its address and key, the fast and the standard model, and where the embedding model for memory runs.
/// Models a reachable server lists are offered as choices. Warnings never decide anything: without a GPU the default models stay,
/// the operator can continue or go back and pick another provider or model.
/// </summary>
internal sealed class ModelsStep(SetupProbes probes, HostFacts host) : ISetupStep
{
    private const string Same = "same";
    private const string Bundled = "bundled";
    private const string Other = "other";

    private static readonly SetupChoice[] _providers =
    [
        new("ollama", "Ollama"),
        new("anthropic", "Anthropic"),
        new("openai-compatible", "OpenAI-compatible server (llama.cpp, vLLM, LM Studio)"),
    ];

    private static readonly SetupChoice[] _embeddingProviders =
    [
        new("ollama", "Ollama"),
        new("openai-compatible", "OpenAI-compatible server"),
    ];

    public string Id => "models";

    public bool AppliesTo(SetupDraft draft) => true;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) => SetupFlow.Run(
        fromEnd,
        () => SetupFlow.Ask(prompter, new SetupQuestion("provider", "Model provider") { Choices = _providers, Default = draft.Provider }, value => ChangeProvider(draft, value)),
        () => draft.Provider == "anthropic"
            ? SetupPart.Skip
            : UrlAnswers.Ask(prompter, new SetupQuestion("modelEndpoint", draft.Provider == "ollama" ? "Ollama URL" : "Server URL")
            {
                Default = draft.ModelEndpoint.Length > 0 ? draft.ModelEndpoint : draft.Provider == "ollama" ? SetupWizard.OllamaEndpoint : "",
                Required = true,
                Hint = draft.Provider == "ollama" ? "the default starts an Ollama container next to Marshal" : "for example http://llama:8080/v1",
                Validate = Validation.Url,
            }, value => draft.ModelEndpoint = value),
        () => draft.Provider == "ollama"
            ? SetupPart.Skip
            : SetupFlow.Secret(prompter, draft, KeyName(draft), draft.Provider == "anthropic" ? "Anthropic API key" : "API key of the server (empty if it needs none)", required: draft.Provider == "anthropic"),
        () => SetupProbing.Run(prompter, draft, "models", SetupProbing.Key("chat", draft.Provider, draft.ModelEndpoint, draft.Secrets.GetValueOrDefault(KeyName(draft), "")), probes.ChatServer, result => draft.FoundChatModels = result.Models),
        () => SetupFlow.Ask(prompter, ModelQuestion("fastModel", "Fast model (short answers, voice)", draft.FoundChatModels, ModelOr(draft.FastModel, draft.Provider, fast: true)), value => draft.FastModel = value),
        () => SetupFlow.Ask(prompter, ModelQuestion("standardModel", "Standard model (everything else)", draft.FoundChatModels, ModelOr(draft.StandardModel, draft.Provider, fast: false)), value => draft.StandardModel = value),
        () => draft.Provider == "ollama"
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, SourceQuestion(draft), value => ChangeSource(draft, value)),
        () => draft.Provider == "ollama" || draft.EmbeddingSource != Other
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("embeddingProvider", "Kind of the embedding server") { Choices = _embeddingProviders, Default = draft.EmbeddingProvider }, value => ChangeEmbeddingProvider(draft, value)),
        () => draft.Provider == "ollama" || draft.EmbeddingSource != Other
            ? SetupPart.Skip
            : UrlAnswers.Ask(prompter, new SetupQuestion("embeddingEndpoint", "URL of the embedding server")
            {
                Default = draft.EmbeddingEndpoint,
                Required = true,
                Hint = draft.EmbeddingProvider == "ollama" ? "for example http://10.0.0.9:11434" : "for example http://embed:8081/v1",
                Validate = Validation.Url,
            }, value => draft.EmbeddingEndpoint = value),
        () => draft.Provider == "ollama" || draft.EmbeddingSource != Other || draft.EmbeddingProvider != "openai-compatible"
            ? SetupPart.Skip
            : SetupFlow.Secret(prompter, draft, SetupWizard.EmbeddingKey, "API key of the embedding server (empty if it needs none)", required: false),
        () =>
        {
            DeriveEmbeddingServer(draft);
            return SetupPart.Skip;
        },
        () => SetupProbing.Run(prompter, draft, "embedding", SetupProbing.Key("embedding", draft.EmbeddingProvider, draft.EmbeddingEndpoint, EmbeddingKeyValue(draft)), probes.EmbeddingServer, result => draft.FoundEmbeddingModels = result.Models),
        () => SetupFlow.Ask(prompter, ModelQuestion("embeddingModel", "Embedding model (multilingual)", draft.FoundEmbeddingModels, draft.EmbeddingModel.Length > 0 ? draft.EmbeddingModel : "bge-m3"), value => draft.EmbeddingModel = value),
        () =>
        {
            draft.OllamaGpu = host.Gpu == true && UsesBundledOllama(draft);
            return Slow(prompter, draft);
        },
        () => Disk(prompter, draft),
        () => Missing(prompter, draft));

    public void Clear(SetupDraft draft)
    {
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft)
    {
        yield return new(Id, "Model provider", _providers.First(choice => choice.Value == draft.Provider).Label);
        if (draft.Provider != "anthropic")
            yield return new(Id, "Model server", draft.ModelEndpoint);
        if (draft.Provider != "ollama")
            yield return new(Id, "API key", SetupFlow.SecretState(draft, KeyName(draft)));
        yield return new(Id, "Fast model", draft.FastModel);
        yield return new(Id, "Standard model", draft.StandardModel);
        yield return new(Id, "Embedding model", $"{draft.EmbeddingModel} at {draft.EmbeddingEndpoint}");
        if (draft.EmbeddingSource == Other && draft.EmbeddingProvider == "openai-compatible")
            yield return new(Id, "Embedding API key", SetupFlow.SecretState(draft, SetupWizard.EmbeddingKey));
    }

    private static string KeyName(SetupDraft draft) => draft.Provider == "anthropic" ? SetupWizard.AnthropicKey : SetupWizard.OpenAiKey;

    private static string EmbeddingKeyValue(SetupDraft draft) =>
        draft.Secrets.GetValueOrDefault(draft.EmbeddingUsesChatKey ? SetupWizard.OpenAiKey : SetupWizard.EmbeddingKey, "");

    private static SetupQuestion ModelQuestion(string id, string text, IReadOnlyList<string> found, string fallback) => new(id, text)
    {
        Choices = found.Count > 0 ? [.. found.Select(model => new SetupChoice(model, model))] : null,
        AllowCustom = found.Count > 0,
        Default = fallback,
        Required = true,
        Validate = Validation.ModelName,
    };

    private static SetupQuestion SourceQuestion(SetupDraft draft)
    {
        SetupChoice[] choices = draft.Provider == "anthropic"
            ?
            [
                new(Bundled, "The Ollama of this install (bge-m3, 1.2 GB)"),
                new(Other, "Another server"),
            ]
            :
            [
                new(Same, "The same server as the chat models"),
                new(Bundled, "The Ollama of this install (bge-m3, 1.2 GB)"),
                new(Other, "Another server"),
            ];
        return new SetupQuestion("embeddingSource", "Where does the memory model (embeddings) run?")
        {
            Choices = choices,
            Default = draft.EmbeddingSource.Length > 0 ? draft.EmbeddingSource : choices[0].Value,
            Hint = draft.Provider == "anthropic" ? "Anthropic has no embeddings; memory needs a multilingual embedding model" : "a chat-only server cannot compute embeddings",
        };
    }

    // A provider change makes the earlier model names and addresses meaningless: they would be offered as defaults otherwise.
    private static void ChangeProvider(SetupDraft draft, string provider)
    {
        if (provider == draft.Provider)
            return;

        draft.Provider = provider;
        draft.ModelEndpoint = "";
        draft.FastModel = "";
        draft.StandardModel = "";
        draft.FoundChatModels = [];
        ChangeSource(draft, "");
        draft.Secrets.Remove(SetupWizard.AnthropicKey);
        draft.Secrets.Remove(SetupWizard.OpenAiKey);
    }

    // The answers of another source do not belong to this one.
    private static void ChangeSource(SetupDraft draft, string source)
    {
        if (source == draft.EmbeddingSource)
            return;

        draft.EmbeddingSource = source;
        draft.EmbeddingProvider = "ollama";
        draft.EmbeddingEndpoint = "";
        draft.FoundEmbeddingModels = [];
        draft.Secrets.Remove(SetupWizard.EmbeddingKey);
    }

    private static void ChangeEmbeddingProvider(SetupDraft draft, string provider)
    {
        if (provider == draft.EmbeddingProvider)
            return;

        draft.EmbeddingProvider = provider;
        draft.FoundEmbeddingModels = [];
        if (provider != "openai-compatible")
            draft.Secrets.Remove(SetupWizard.EmbeddingKey);
    }

    private static void DeriveEmbeddingServer(SetupDraft draft)
    {
        draft.EmbeddingUsesChatKey = false;
        switch (draft.Provider == "ollama" ? Same : draft.EmbeddingSource)
        {
            case Same:
                draft.EmbeddingProvider = draft.Provider == "ollama" ? "ollama" : "openai-compatible";
                draft.EmbeddingEndpoint = draft.ModelEndpoint;
                draft.EmbeddingUsesChatKey = draft.Provider == "openai-compatible" && draft.Secrets.ContainsKey(SetupWizard.OpenAiKey);
                break;
            case Bundled:
                draft.EmbeddingProvider = "ollama";
                draft.EmbeddingEndpoint = SetupWizard.OllamaEndpoint;
                break;
        }
    }

    private static bool UsesBundledOllama(SetupDraft draft) =>
        (draft.Provider == "ollama" && ComposeRenderer.IsOllamaService(draft.ModelEndpoint)) || ComposeRenderer.IsOllamaService(draft.EmbeddingEndpoint);

    // The models the Ollama of this install has to download.
    private static List<string> BundledModels(SetupDraft draft)
    {
        var models = new List<string>();
        if (draft.Provider == "ollama" && ComposeRenderer.IsOllamaService(draft.ModelEndpoint))
            models.AddRange([draft.FastModel, draft.StandardModel]);
        if (draft.EmbeddingProvider == "ollama" && ComposeRenderer.IsOllamaService(draft.EmbeddingEndpoint))
            models.Add(draft.EmbeddingModel);
        return [.. models.Where(model => model.Length > 0).Distinct()];
    }

    private static string Size(List<string> models)
    {
        double total = models.Sum(model => KnownModels.DownloadGb(model) ?? 0);
        if (total <= 0)
            return "an unknown amount";

        string size = $"{Math.Ceiling(total).ToString(CultureInfo.InvariantCulture)} GB";
        return models.Any(model => KnownModels.DownloadGb(model) is null) ? $"at least {size}" : $"about {size}";
    }

    private SetupPart Slow(ISetupPrompter prompter, SetupDraft draft)
    {
        if (host.Gpu != false || draft.Provider != "ollama" || !ComposeRenderer.IsOllamaService(draft.ModelEndpoint))
            return SetupPart.Skip;

        List<string> models = BundledModels(draft);
        string disk = host.FreeDiskGb is { } free ? $" {free.ToString(CultureInfo.InvariantCulture)} GB are free on this host." : "";
        string text = $"No NVIDIA GPU was found, so {string.Join(" and ", models.Take(2))} run on the CPU. Replies will be slow, voice answers may take a minute. "
            + $"The models need {Size(models)} of downloads.{disk} "
            + "Continue to keep them, or go back to pick another provider or smaller models.";
        return prompter.Warn("gpu", text, canRetry: false) == SetupWarningChoice.Back ? SetupPart.Back : SetupPart.Skip;
    }

    private SetupPart Disk(ISetupPrompter prompter, SetupDraft draft)
    {
        List<string> models = BundledModels(draft);
        if (host.FreeDiskGb is not { } free || models.Count == 0 || models.Sum(model => KnownModels.DownloadGb(model) ?? 0) <= free)
            return SetupPart.Skip;

        string text = $"The models of this install need {Size(models)} of downloads, but only {free.ToString(CultureInfo.InvariantCulture)} GB are free on this host. Free up space, or go back to pick smaller models or another provider.";
        return prompter.Warn("disk", text, canRetry: false) == SetupWarningChoice.Back ? SetupPart.Back : SetupPart.Skip;
    }

    // A model the server did not list is a hint, never an error: it may be added later.
    private static SetupPart Missing(ISetupPrompter prompter, SetupDraft draft)
    {
        string[] missing =
        [
            .. new[] { (draft.FoundChatModels, draft.FastModel), (draft.FoundChatModels, draft.StandardModel), (draft.FoundEmbeddingModels, draft.EmbeddingModel) }
                .Where(pair => pair.Item1.Count > 0 && !pair.Item1.Contains(pair.Item2) && !pair.Item1.Contains(pair.Item2 + ":latest"))
                .Select(pair => pair.Item2)
                .Distinct(),
        ];
        if (missing.Length == 0)
            return SetupPart.Skip;

        string text = $"The server does not list {string.Join(", ", missing)}. Marshal will not find it until it is added there. Continue, or go back to pick a listed model.";
        return prompter.Warn("modelsMissing", text, canRetry: false) == SetupWarningChoice.Back ? SetupPart.Back : SetupPart.Skip;
    }

    private static string ModelOr(string current, string provider, bool fast) =>
        current.Length > 0 ? current : provider switch
        {
            "anthropic" => fast ? "claude-haiku-5-5" : "claude-sonnet-5-5",
            "ollama" => fast ? "qwen3:8b" : "qwen3:30b",
            _ => "qwen3",
        };
}
