using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class SetupWizardTests
{
    private static readonly string[] _defaultOrder =
    [
        "language", "demo", "haUrl", "provider", "modelEndpoint", "fastModel", "standardModel", "embeddingModel",
        "reach", "hostAddress", "httpsPort", "configEditor", "services", "review",
    ];

    [Fact]
    public void Defaults_AskTheQuestionsInTheSpecifiedOrder()
    {
        var prompter = new ScriptedSetupPrompter();

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Equal(_defaultOrder, prompter.Asked);
        Assert.Equal("en", answers.Language);
        Assert.Equal("ollama", answers.Provider);
        Assert.Equal("http://ollama:11434", answers.ModelEndpoint);
        Assert.Equal(("qwen3:8b", "qwen3:30b"), (answers.FastModel, answers.StandardModel));
        Assert.Equal(("ollama", "http://ollama:11434", "bge-m3"), (answers.EmbeddingProvider, answers.EmbeddingEndpoint, answers.EmbeddingModel));
        Assert.Empty(answers.Services);
        Assert.False(answers.Demo);
        Assert.Empty(answers.Secrets);
    }

    [Fact]
    public void Demo_SkipsHomeAssistantAndServices()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("demo", "y");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.True(answers.Demo);
        Assert.DoesNotContain("haUrl", prompter.Asked);
        Assert.DoesNotContain("services", prompter.Asked);
        Assert.Contains("reach", prompter.Asked);
    }

    [Fact]
    public void Back_ReturnsToThePreviousQuestionWithTheEarlierAnswerAsDefault()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("modelEndpoint", "http://gpu-box:11434", "")
            .Script("fastModel", "<", "qwen3:4b");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Equal(["modelEndpoint", "fastModel", "modelEndpoint", "fastModel"], prompter.Asked.SkipWhile(id => id != "modelEndpoint").Take(4));
        Assert.Equal("http://gpu-box:11434", prompter.Questions["modelEndpoint"].Default);
        Assert.Equal("http://gpu-box:11434", answers.ModelEndpoint);
        Assert.Equal("qwen3:4b", answers.FastModel);
    }

    [Fact]
    public void Back_FromTheFirstQuestionOfAStep_GoesIntoThePreviousStep()
    {
        // The first question of the models step is the provider; back goes to the last question of Home Assistant.
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.local:8123", "http://ha2.local:8123")
            .Script("ha_token", "tok", "")
            .Script("provider", "<", "");

        SetupDraft answers = new SetupWizard(prompter).Run();

        int provider = prompter.Asked.IndexOf("provider");
        Assert.Equal("ha_token", prompter.Asked[provider - 1]);
        Assert.Equal("http://ha.local:8123", answers.HaUrl);
        Assert.Equal("tok", answers.Secrets["ha_token"]);
    }

    [Fact]
    public void Back_FromTheVeryFirstQuestion_AsksItAgain()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("language", "<", "de");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Equal(["language", "language", "demo"], prompter.Asked.Take(3));
        Assert.Equal("de", answers.Language);
    }

    [Fact]
    public void Back_FromTheReview_ReturnsToTheLastStepThatApplies()
    {
        // Demo skips the services: the last step before the review is the reach step.
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("demo", "y").Script("review", "<", "");

        new SetupWizard(prompter).Run();

        Assert.Equal(["configEditor", "review", "configEditor", "review"], prompter.Asked.Skip(prompter.Asked.IndexOf("configEditor")).ToList());
    }

    [Fact]
    public void Back_AcrossAStepThatDoesNotApply_SkipsIt()
    {
        // Demo: going back from the models step passes the Home Assistant step, which does not apply, and lands on the question for it.
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("demo", "y", "y").Script("provider", "<", "");

        new SetupWizard(prompter).Run();

        List<string> afterProvider = [.. prompter.Asked.SkipWhile(id => id != "provider").Skip(1)];
        Assert.Equal("demo", afterProvider[0]);
        Assert.DoesNotContain("haUrl", prompter.Asked);
    }

    [Fact]
    public void Review_ShowsEveryAnswerWithoutSecretValues()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.local:8123").Script("ha_token", "tok-very-secret")
            .Script("provider", "anthropic").Script("anthropic_key", "sk-very-secret");

        new SetupWizard(prompter).Run();

        IReadOnlyList<SetupReviewLine> lines = Assert.Single(prompter.Reviews);
        string text = string.Join("\n", lines.Select(line => $"{line.Label}: {line.Value}"));
        Assert.DoesNotContain("very-secret", text, StringComparison.Ordinal);
        Assert.Contains("http://ha.local:8123", text, StringComparison.Ordinal);
        Assert.Contains("claude-sonnet-5-5", text, StringComparison.Ordinal);
        Assert.All(lines, line => Assert.NotEmpty(line.Id));
    }

    [Fact]
    public void Review_ChoosingALine_OpensItsStepAgainWithTheEarlierAnswers()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("provider", "anthropic").Script("anthropic_key", "sk-1", "")
            .Script("review", "models", "")
            .Script("standardModel", "claude-sonnet-5-5", "claude-opus-5-5");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Equal(2, prompter.Reviews.Count);
        Assert.Equal("claude-opus-5-5", answers.StandardModel);
        // Enter keeps the secret that was typed before.
        Assert.Equal("sk-1", answers.Secrets["anthropic_key"]);
        Assert.Equal("anthropic", answers.Provider);
    }

    [Fact]
    public void Review_SwitchingToDemo_DropsTheAnswersOfStepsThatNoLongerApply()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.local:8123").Script("ha_token", "tok")
            .Script("services", "searxng").Script("searxngUrl", "http://search.local:8080")
            .Script("review", "demo", "")
            .Script("demo", "n", "y");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.True(answers.Demo);
        Assert.Equal("", answers.HaUrl);
        Assert.Empty(answers.Services);
        Assert.Empty(answers.ServiceData);
        Assert.DoesNotContain("ha_token", answers.Secrets.Keys);
    }

    [Fact]
    public void Review_SwitchingFromDemoToReal_AsksTheStepsThatNowApply()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("demo", "y", "n")
            .Script("review", "demo", "")
            .Script("haUrl", "http://ha.local:8123").Script("ha_token", "tok");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.False(answers.Demo);
        Assert.Equal("http://ha.local:8123", answers.HaUrl);
        Assert.Equal("tok", answers.Secrets["ha_token"]);
    }

    [Fact]
    public void Steps_AreAnOrderedListOfIds()
    {
        Assert.Equal(["language", "demo", "homeAssistant", "models", "reach", "editor", "services"], SetupWizard.StepIds);
    }

    [Fact]
    public void Anthropic_AsksForTheApiKeyAndAnEmbeddingServer()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("provider", "anthropic").Script("anthropic_key", "sk-test");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.DoesNotContain("modelEndpoint", prompter.Asked);
        Assert.Contains("anthropic_key", prompter.Asked);
        Assert.Contains("embeddingSource", prompter.Asked);
        Assert.DoesNotContain("embeddingEndpoint", prompter.Asked);
        Assert.Equal("sk-test", answers.Secrets["anthropic_key"]);
        Assert.Equal("claude-haiku-5-5", answers.FastModel);
        Assert.Equal("ollama", answers.EmbeddingProvider);
    }

    [Fact]
    public void OpenAiCompatible_NeedsAnEndpointAndKeepsTheKeyOptional()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.True(prompter.Questions["modelEndpoint"].Required);
        Assert.Contains("openai_key", prompter.Asked);
        Assert.Empty(answers.Secrets);
        Assert.Equal("openai-compatible", answers.EmbeddingProvider);
        Assert.Equal("http://llama:8080/v1", answers.EmbeddingEndpoint);
    }

    [Fact]
    public void HomeAssistantUrl_AsksForTheToken()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("haUrl", "http://ha.local:8123").Script("ha_token", "abc");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Equal("http://ha.local:8123", answers.HaUrl);
        Assert.Equal("abc", answers.Secrets["ha_token"]);
    }

    [Fact]
    public void Sso_AsksForTheProviderDetailsAndTheClientSecret_WithADomain()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("reach", "domain").Script("publicDomain", "marshal.example.com")
            .Script("services", "sso")
            .Script("oidcAuthority", "https://auth.example.com/application/o/marshal/")
            .Script("oidcClientId", "marshal")
            .Script("oidc_client", "shh")
            .Script("oidcAdminGroup", "marshal-admins");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Equal(["sso"], answers.Services);
        Assert.Equal(("https://auth.example.com/application/o/marshal/", "marshal", "marshal-admins"), (answers.Data("sso").Get("oidcAuthority"), answers.Data("sso").Get("oidcClientId"), answers.Data("sso").Get("oidcAdminGroup")));
        Assert.Equal("shh", answers.Secrets["oidc_client"]);
    }

    [Fact]
    public void Sso_IsNotOfferedOnTheLan()
    {
        var prompter = new ScriptedSetupPrompter();

        new SetupWizard(prompter).Run();

        Assert.DoesNotContain("sso", prompter.ManyQuestions["services"].Choices.Select(choice => choice.Value));
        Assert.DoesNotContain(prompter.Asked, id => id.StartsWith("oidc", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("modelEndpoint", "not a url", "http://ollama:11434")]
    [InlineData("fastModel", "qwen 3", "qwen3:4b")]
    [InlineData("embeddingModel", "bge m3", "bge-m3")]
    [InlineData("haUrl", "homeassistant.local", "http://homeassistant.local:8123")]
    public void InvalidAnswer_IsReportedAndTheNextOneUsed(string id, string invalid, string valid)
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script(id, invalid, valid).Script("ha_token", "t");

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error);
        Assert.Equal(valid, prompter.Answers[id]);
        Assert.NotNull(answers);
    }

    [Fact]
    public void AnswersPrompter_UsesGivenAnswersAndDefaultsForTheRest()
    {
        var prompter = new AnswersPrompter(new Dictionary<string, string> { ["language"] = "de", ["reach"] = "proxy", ["proxyLocation"] = "machine", ["proxyAddress"] = "10.0.0.0/8", ["publicDomain"] = "m.example.com" }, new Dictionary<string, string>());

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Equal("de", answers.Language);
        Assert.Equal("ollama", answers.Provider);
        Assert.Equal(["10.0.0.0/8"], answers.TrustedProxies);
        Assert.Empty(prompter.Missing);
        Assert.Empty(prompter.Problems);
    }

    [Fact]
    public void AnswersPrompter_MissingRequiredSecret_IsListedByName()
    {
        var prompter = new AnswersPrompter(new Dictionary<string, string> { ["provider"] = "anthropic" }, new Dictionary<string, string>());

        new SetupWizard(prompter).Run();

        string missing = Assert.Single(prompter.Missing);
        Assert.Contains("anthropic_key", missing, StringComparison.Ordinal);
    }

    [Fact]
    public void AnswersPrompter_MissingRequiredAnswer_IsListed()
    {
        var prompter = new AnswersPrompter(new Dictionary<string, string> { ["provider"] = "openai-compatible" }, new Dictionary<string, string>());

        new SetupWizard(prompter).Run();

        Assert.Contains(prompter.Missing, entry => entry.Contains("modelEndpoint", StringComparison.Ordinal));
    }

    [Fact]
    public void AnswersPrompter_InvalidValue_IsAProblemNamingTheAnswer()
    {
        var prompter = new AnswersPrompter(new Dictionary<string, string> { ["provider"] = "gemini", ["fastModel"] = "a b" }, new Dictionary<string, string>());

        new SetupWizard(prompter).Run();

        Assert.Contains(prompter.Problems, entry => entry.Contains("provider", StringComparison.Ordinal));
        Assert.Contains(prompter.Problems, entry => entry.Contains("fastModel", StringComparison.Ordinal));
    }

    [Fact]
    public void AnswersPrompter_SecretGivenAsAnAnswer_IsRefused()
    {
        var prompter = new AnswersPrompter(
            new Dictionary<string, string> { ["provider"] = "anthropic", ["anthropic_key"] = "sk-literal" },
            new Dictionary<string, string>());

        new SetupWizard(prompter).Run();

        Assert.Contains(prompter.Problems, entry => entry.Contains("anthropic_key", StringComparison.Ordinal) && entry.Contains("--secret", StringComparison.Ordinal));
        Assert.DoesNotContain(prompter.Problems.Concat(prompter.Missing), entry => entry.Contains("sk-literal", StringComparison.Ordinal));
    }

    [Fact]
    public void AnswersPrompter_SecretFromFile_IsUsed()
    {
        var prompter = new AnswersPrompter(
            new Dictionary<string, string> { ["provider"] = "anthropic" },
            new Dictionary<string, string> { ["anthropic_key"] = "sk-from-file" });

        SetupDraft answers = new SetupWizard(prompter).Run();

        Assert.Equal("sk-from-file", answers.Secrets["anthropic_key"]);
        Assert.Empty(prompter.Missing);
    }
}
