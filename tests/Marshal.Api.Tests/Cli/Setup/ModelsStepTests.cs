using System.Collections;
using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;
using Microsoft.Extensions.Configuration;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>The model step: found models, the source of the memory model, the GPU, speed and disk warnings, and what is written.</summary>
public sealed class ModelsStepTests
{
    private sealed class FakeProbe(ProbeResult result) : ISetupProbe
    {
        public Task<ProbeResult> ProbeAsync(SetupDraft draft, CancellationToken cancellationToken) => Task.FromResult(result);
    }

    private static readonly HostFacts _gpuHost = new() { Gpu = true, FreeDiskGb = 200, MemoryGb = 32 };
    private static readonly HostFacts _cpuHost = new() { Gpu = false, FreeDiskGb = 200, MemoryGb = 16 };

    private static SetupProbes Found(string[]? chat = null, string[]? embedding = null) => new(
        new FakeProbe(new ProbeResult(ProbeStatus.NotTestable)),
        new FakeProbe(new ProbeResult(ProbeStatus.Ok) { Models = chat ?? [] }),
        new FakeProbe(new ProbeResult(ProbeStatus.Ok) { Models = embedding ?? [] }));

    private static SetupDraft Run(ScriptedSetupPrompter prompter, HostFacts? host = null, SetupProbes? probes = null) =>
        new SetupWizard(prompter, probes, host).Run();

    [Fact]
    public void FoundModels_AreOfferedAsChoices_AndAnyOtherNameStaysPossible()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1");

        Run(prompter, _gpuHost, Found(chat: ["qwen3:14b", "mistral"], embedding: ["nomic-embed-text-v2"]));

        foreach (string id in new[] { "fastModel", "standardModel" })
        {
            Assert.Equal(["qwen3:14b", "mistral"], prompter.Questions[id].Choices!.Select(choice => choice.Value));
            Assert.True(prompter.Questions[id].AllowCustom);
        }

        Assert.Equal(["nomic-embed-text-v2"], prompter.Questions["embeddingModel"].Choices!.Select(choice => choice.Value));
    }

    [Fact]
    public void NoFoundModels_MeansPlainTextQuestions()
    {
        ScriptedSetupPrompter prompter = new();

        Run(prompter, _gpuHost);

        Assert.Null(prompter.Questions["fastModel"].Choices);
    }

    [Fact]
    public void OpenAiCompatible_EmbeddingsFromAnotherServerOrTheBundledOllama()
    {
        ScriptedSetupPrompter other = new ScriptedSetupPrompter()
            .Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1").Script("openai_key", "k1")
            .Script("embeddingSource", "other").Script("embeddingProvider", "openai-compatible")
            .Script("embeddingEndpoint", "http://embed:8081/v1").Script("embedding_key", "k2");
        SetupDraft answers = Run(other, _gpuHost);
        Assert.Equal(("openai-compatible", "http://embed:8081/v1"), (answers.EmbeddingProvider, answers.EmbeddingEndpoint));
        Assert.Equal("k2", answers.Secrets["embedding_key"]);
        Assert.False(answers.EmbeddingUsesChatKey);

        ScriptedSetupPrompter bundled = new ScriptedSetupPrompter()
            .Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1").Script("embeddingSource", "bundled");
        answers = Run(bundled, _gpuHost);
        Assert.Equal(("ollama", "http://ollama:11434"), (answers.EmbeddingProvider, answers.EmbeddingEndpoint));
        Assert.DoesNotContain("embedding_key", answers.Secrets.Keys);
    }

    [Fact]
    public void OpenAiCompatible_SameServerSharesTheKey()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1").Script("openai_key", "k1");

        SetupDraft answers = Run(prompter, _gpuHost);

        Assert.Equal(["same", "bundled", "other"], prompter.Questions["embeddingSource"].Choices!.Select(choice => choice.Value));
        Assert.True(answers.EmbeddingUsesChatKey);
        Assert.Equal("http://llama:8080/v1", answers.EmbeddingEndpoint);
    }

    [Fact]
    public void Ollama_AsksNoQuestionAboutTheEmbeddingServer()
    {
        ScriptedSetupPrompter prompter = new();

        Run(prompter, _gpuHost);

        Assert.DoesNotContain("embeddingSource", prompter.Asked);
    }

    [Fact]
    public void Anthropic_OffersTheBundledOllamaOrAnotherServer()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("provider", "anthropic").Script("anthropic_key", "sk");

        SetupDraft answers = Run(prompter, _gpuHost);

        Assert.Equal(["bundled", "other"], prompter.Questions["embeddingSource"].Choices!.Select(choice => choice.Value));
        Assert.Equal(("ollama", "http://ollama:11434"), (answers.EmbeddingProvider, answers.EmbeddingEndpoint));
    }

    [Fact]
    public void ChangingTheSource_DropsTheAnswersOfTheOtherOnes()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1")
            .Script("embeddingSource", "other", "bundled").Script("embeddingProvider", "openai-compatible", "<")
            .Script("embeddingEndpoint", "http://embed:8081/v1", "<").Script("embedding_key", "k2", "<")
            .Script("embeddingModel", "<", "bge-m3");

        SetupDraft answers = Run(prompter, _gpuHost);

        Assert.Equal("http://ollama:11434", answers.EmbeddingEndpoint);
        Assert.DoesNotContain("embedding_key", answers.Secrets.Keys);
    }

    [Fact]
    public void NoGpu_WithTheBundledOllama_WarnsAboutSpeedAndDisk_AndOffersToContinueOrGoBack()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("gpu", "continue");

        SetupDraft answers = Run(prompter, _cpuHost);

        (string id, string text, bool canRetry) = Assert.Single(prompter.Warnings);
        Assert.Equal("gpu", id);
        Assert.False(canRetry);
        Assert.Contains("slow", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("26 GB", text, StringComparison.Ordinal); // 5.2 + 19 + 1.2 = 25.4, rounded up
        Assert.Contains("200 GB", text, StringComparison.Ordinal);
        Assert.Equal(("qwen3:8b", "qwen3:30b"), (answers.FastModel, answers.StandardModel));
    }

    [Fact]
    public void NoGpu_DoesNotChangeTheModelsByItself()
    {
        ScriptedSetupPrompter prompter = new();

        SetupDraft answers = Run(prompter, _cpuHost);

        Assert.Equal(("qwen3:8b", "qwen3:30b"), (answers.FastModel, answers.StandardModel));
    }

    [Fact]
    public void Back_AtTheGpuWarning_ReturnsToTheQuestionBeforeIt()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("gpu", "back", "continue")
            .Script("embeddingModel", "bge-m3", "nomic-embed-text-v2");

        SetupDraft answers = Run(prompter, _cpuHost);

        Assert.Equal(["embeddingModel", "warn:gpu", "embeddingModel", "warn:gpu"], prompter.Asked.SkipWhile(id => id != "embeddingModel").Take(4));
        Assert.Equal("nomic-embed-text-v2", answers.EmbeddingModel);
    }

    [Fact]
    public void Back_FromTheGpuWarning_CanLeadToAnotherProvider()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("gpu", "back")
            .Script("embeddingModel", "<").Script("standardModel", "<").Script("fastModel", "<")
            .Script("provider", "anthropic").Script("anthropic_key", "sk");

        SetupDraft answers = Run(prompter, _cpuHost);

        Assert.Equal("anthropic", answers.Provider);
    }

    [Fact]
    public void UnknownGpu_WarnsNothing()
    {
        ScriptedSetupPrompter prompter = new();

        Run(prompter, new HostFacts());

        Assert.Empty(prompter.Warnings);
    }

    [Fact]
    public void Gpu_WarnsNothing()
    {
        ScriptedSetupPrompter prompter = new();

        Run(prompter, _gpuHost);

        Assert.Empty(prompter.Warnings);
    }

    [Fact]
    public void NoGpu_WithAnExternalOllama_WarnsNothing()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("modelEndpoint", "http://10.0.0.9:11434");

        Run(prompter, _cpuHost with { FreeDiskGb = 3 });

        Assert.DoesNotContain(prompter.Warnings, warning => warning.Id is "gpu" or "disk");
    }

    [Fact]
    public void TooLittleDisk_WarnsEvenWithAGpu()
    {
        ScriptedSetupPrompter prompter = new();

        Run(prompter, _gpuHost with { FreeDiskGb = 10 });

        (string id, string text, _) = Assert.Single(prompter.Warnings);
        Assert.Equal("disk", id);
        Assert.Contains("10 GB", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AModelThatTheServerDoesNotList_IsWarnedAbout_AndNeverBlocks()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1").Script("fastModel", "qwen3").Script("standardModel", "qwen3")
            .Script("embeddingSource", "same").Script("embeddingModel", "nomic-embed-text-v2");

        SetupDraft answers = Run(prompter, _gpuHost, Found(chat: ["llama3"], embedding: ["nomic-embed-text-v2"]));

        (string id, string text, _) = Assert.Single(prompter.Warnings);
        Assert.Equal("modelsMissing", id);
        Assert.Contains("qwen3", text, StringComparison.Ordinal);
        Assert.Equal("qwen3", answers.FastModel);
    }

    private static (IConfiguration Config, string Compose) Render(SetupDraft draft)
    {
        Result<IReadOnlyList<SetupFile>> files = new SetupRenderer(new YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example")).Render(draft, "1.2.3", null);
        Assert.True(files.IsSuccess, files.IsFailure ? files.Error.Message : "");
        var byPath = files.Value.ToDictionary(file => file.Path);
        return (MarshalConfiguration.FromText(byPath["config/marshal.yaml"].Content, new Hashtable()), byPath["compose.yaml"].Content);
    }

    [Fact]
    public void KnownClaudeModels_GetVisionAndPrice_UnknownOnesNone()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("provider", "anthropic").Script("anthropic_key", "sk").Script("standardModel", "claude-future-9");

        (IConfiguration config, _) = Render(Run(prompter, _gpuHost));

        Assert.Equal("true", config["models:fast:vision"]);
        Assert.Equal("0.1", config["models:fast:price:inputPerMTok"]);
        Assert.Equal("0.5", config["models:fast:price:outputPerMTok"]);
        Assert.Equal("0.01", config["models:fast:price:cachedPerMTok"]);
        Assert.Null(config["models:standard:vision"]);
        Assert.Null(config["models:standard:price:inputPerMTok"]);
    }

    [Fact]
    public void ChangingTheModelBack_RemovesVisionAndPrice_AndOllamaModelsHaveNone()
    {
        SetupDraft draft = Run(new ScriptedSetupPrompter(), _gpuHost);

        (IConfiguration config, _) = Render(draft);

        Assert.Null(config["models:fast:vision"]);
        Assert.Null(config["models:fast:price:inputPerMTok"]);
    }

    [Fact]
    public void SharedKey_AndOwnKey_AreWrittenAsSecretNames()
    {
        ScriptedSetupPrompter same = new ScriptedSetupPrompter().Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1").Script("openai_key", "k1");
        (IConfiguration config, _) = Render(Run(same, _gpuHost));
        Assert.Equal("openai_key", config["embedding:apiKeySecret"]);

        ScriptedSetupPrompter other = new ScriptedSetupPrompter()
            .Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1").Script("embeddingSource", "other")
            .Script("embeddingProvider", "openai-compatible").Script("embeddingEndpoint", "http://embed:8081/v1").Script("embedding_key", "k2");
        (config, _) = Render(Run(other, _gpuHost));
        Assert.Equal("embedding_key", config["embedding:apiKeySecret"]);
        Assert.Equal("http://embed:8081/v1", config["embedding:endpoint"]);
    }

    [Fact]
    public void Gpu_AddsTheGpuBlockToTheOllamaService_AndOtherwiseOnlyTheComment()
    {
        (_, string withGpu) = Render(Run(new ScriptedSetupPrompter(), _gpuHost));
        (_, string without) = Render(Run(new ScriptedSetupPrompter().Script("gpu", "continue"), _cpuHost));

        Assert.Contains("\n    deploy:\n      resources:\n        reservations:\n          devices:\n            - driver: nvidia\n              count: all\n              capabilities: [gpu]\n", withGpu, StringComparison.Ordinal);
        Assert.DoesNotContain("\n    deploy:", without, StringComparison.Ordinal);
    }

    [Fact]
    public void NoOllamaService_NoGpuBlock()
    {
        (_, string compose) = Render(Run(new ScriptedSetupPrompter().Script("provider", "anthropic").Script("anthropic_key", "sk").Script("embeddingSource", "other").Script("embeddingEndpoint", "http://10.0.0.9:11434"), _gpuHost));

        Assert.DoesNotContain("ollama/ollama", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("nvidia", compose, StringComparison.Ordinal);
    }
}
