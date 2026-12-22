using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>The model provider with its address and key, the fast and the standard model, and the embedding model.</summary>
internal sealed class ModelsStep(SetupProbes probes) : ISetupStep
{
    private static readonly SetupChoice[] _providers =
    [
        new("ollama", "Ollama"),
        new("anthropic", "Anthropic"),
        new("openai-compatible", "OpenAI-compatible server (llama.cpp, vLLM, LM Studio)"),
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
        () => SetupProbing.Run(prompter, draft, "models", SetupProbing.Key("chat", draft.Provider, draft.ModelEndpoint, draft.Secrets.GetValueOrDefault(KeyName(draft), "")), probes.ChatServer, _ => { }),
        () => SetupFlow.Ask(prompter, new SetupQuestion("fastModel", "Fast model (short answers, voice)") { Default = ModelOr(draft.FastModel, draft.Provider, fast: true), Required = true, Validate = Validation.ModelName }, value => draft.FastModel = value),
        () => SetupFlow.Ask(prompter, new SetupQuestion("standardModel", "Standard model (everything else)") { Default = ModelOr(draft.StandardModel, draft.Provider, fast: false), Required = true, Validate = Validation.ModelName }, value => draft.StandardModel = value),
        () => draft.Provider != "anthropic"
            ? SetupPart.Skip
            : UrlAnswers.Ask(prompter, new SetupQuestion("embeddingEndpoint", "Ollama URL for the embedding model")
            {
                Default = draft.EmbeddingEndpoint.Length > 0 ? draft.EmbeddingEndpoint : SetupWizard.OllamaEndpoint,
                Required = true,
                Hint = "Anthropic has no embeddings; memory uses a multilingual model on Ollama",
                Validate = Validation.Url,
            }, value => draft.EmbeddingEndpoint = value),
        () => SetupFlow.Ask(prompter, new SetupQuestion("embeddingModel", "Embedding model (multilingual)") { Default = draft.EmbeddingModel.Length > 0 ? draft.EmbeddingModel : "bge-m3", Required = true, Validate = Validation.ModelName }, value => draft.EmbeddingModel = value),
        () =>
        {
            draft.EmbeddingProvider = draft.Provider == "openai-compatible" ? "openai-compatible" : "ollama";
            if (draft.Provider != "anthropic")
                draft.EmbeddingEndpoint = draft.ModelEndpoint;
            draft.EmbeddingUsesChatKey = draft.Provider == "openai-compatible";
            return SetupPart.Skip;
        },
        () => SetupProbing.Run(prompter, draft, "embedding", SetupProbing.Key("embedding", draft.EmbeddingProvider, draft.EmbeddingEndpoint, draft.Secrets.GetValueOrDefault(SetupWizard.OpenAiKey, "")), probes.EmbeddingServer, _ => { }));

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
    }

    private static string KeyName(SetupDraft draft) => draft.Provider == "anthropic" ? SetupWizard.AnthropicKey : SetupWizard.OpenAiKey;

    // A provider change makes the earlier model names and addresses meaningless: they would be offered as defaults otherwise.
    private static void ChangeProvider(SetupDraft draft, string provider)
    {
        if (provider == draft.Provider)
            return;

        draft.Provider = provider;
        draft.ModelEndpoint = "";
        draft.FastModel = "";
        draft.StandardModel = "";
        draft.EmbeddingEndpoint = "";
        draft.Secrets.Remove(SetupWizard.AnthropicKey);
        draft.Secrets.Remove(SetupWizard.OpenAiKey);
    }

    private static string ModelOr(string current, string provider, bool fast) =>
        current.Length > 0 ? current : provider switch
        {
            "anthropic" => fast ? "claude-haiku-5-5" : "claude-sonnet-5-5",
            "ollama" => fast ? "qwen3:8b" : "qwen3:30b",
            _ => "qwen3",
        };
}
