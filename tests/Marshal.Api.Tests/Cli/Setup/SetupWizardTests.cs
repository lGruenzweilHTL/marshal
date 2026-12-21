using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class SetupWizardTests
{
    [Fact]
    public void Defaults_AskTheQuestionsInTheSpecifiedOrder()
    {
        var prompter = new ScriptedSetupPrompter();

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.Equal(
            ["language", "provider", "modelEndpoint", "fastModel", "standardModel", "embeddingModel", "haUrl", "publicDomain", "loginProvider", "demo", "searxngUrl"],
            prompter.Asked);
        Assert.Equal("en", answers.Language);
        Assert.Equal("ollama", answers.Provider);
        Assert.Equal("http://ollama:11434", answers.ModelEndpoint);
        Assert.Equal(("qwen3:8b", "qwen3:30b"), (answers.FastModel, answers.StandardModel));
        Assert.Equal(("ollama", "http://ollama:11434", "bge-m3"), (answers.EmbeddingProvider, answers.EmbeddingEndpoint, answers.EmbeddingModel));
        Assert.Equal("local", answers.LoginProvider);
        Assert.False(answers.Demo);
        Assert.Empty(answers.Secrets);
    }

    [Fact]
    public void Anthropic_AsksForTheApiKeyAndAnEmbeddingServer()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("provider", "anthropic").Script("anthropic_key", "sk-test");

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.DoesNotContain("modelEndpoint", prompter.Asked);
        Assert.Contains("anthropic_key", prompter.Asked);
        Assert.Contains("embeddingEndpoint", prompter.Asked);
        Assert.Equal("sk-test", answers.Secrets["anthropic_key"]);
        Assert.Equal("claude-haiku-5-5", answers.FastModel);
        Assert.Equal("ollama", answers.EmbeddingProvider);
    }

    [Fact]
    public void OpenAiCompatible_NeedsAnEndpointAndKeepsTheKeyOptional()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("provider", "openai-compatible").Script("modelEndpoint", "http://llama:8080/v1");

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.True(prompter.Questions["modelEndpoint"].Required);
        Assert.Contains("openai_key", prompter.Asked);
        Assert.Empty(answers.Secrets);
        Assert.Equal("openai-compatible", answers.EmbeddingProvider);
        Assert.Equal("http://llama:8080/v1", answers.EmbeddingEndpoint);
    }

    [Theory]
    [InlineData("modelEndpoint", "not a url", "http://ollama:11434")]
    [InlineData("fastModel", "qwen 3", "qwen3:4b")]
    [InlineData("embeddingModel", "bge m3", "bge-m3")]
    [InlineData("haUrl", "homeassistant.local", "http://homeassistant.local:8123")]
    public void InvalidAnswer_IsReportedAndTheNextOneUsed(string id, string invalid, string valid)
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script(id, invalid, valid).Script("ha_token", "t");

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error);
        Assert.Equal(valid, prompter.Answers[id]);
        Assert.NotNull(answers);
    }

    [Fact]
    public void InvalidProxyAddress_IsRefusedAndAskedAgain()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("publicDomain", "marshal.example.com")
            .Script("trustedProxies", "10.0.0.300", "172.18.0.0/16, 10.0.0.5");

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error && note.Text.Contains("10.0.0.300", StringComparison.Ordinal));
        Assert.Equal(["172.18.0.0/16", "10.0.0.5"], answers.TrustedProxies);
        Assert.Equal("marshal.example.com", answers.PublicDomain);
    }

    [Fact]
    public void Proxies_AreOnlyAskedWithAPublicDomain()
    {
        var prompter = new ScriptedSetupPrompter();

        new SetupWizard(prompter).Run();

        Assert.DoesNotContain("trustedProxies", prompter.Asked);
    }

    [Fact]
    public void DomainWithAScheme_IsRefused()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("publicDomain", "https://marshal.example.com", "marshal.example.com");

        new SetupWizard(prompter).Run();

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error);
    }

    [Fact]
    public void HomeAssistantUrl_AsksForTheToken()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("haUrl", "http://ha.local:8123").Script("ha_token", "abc");

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.Equal("http://ha.local:8123", answers.HaUrl);
        Assert.Equal("abc", answers.Secrets["ha_token"]);
    }

    [Fact]
    public void DemoOnly_SkipsHomeAssistantAndIntegrations()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("demo", "y");

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.True(answers.Demo);
        Assert.Equal("", answers.HaUrl);
        Assert.Equal("", answers.SearxngUrl);
        Assert.DoesNotContain("ha_token", prompter.Asked);
    }

    [Fact]
    public void Oidc_AsksForTheProviderDetailsAndTheClientSecret()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("loginProvider", "oidc")
            .Script("oidcAuthority", "https://auth.example.com/application/o/marshal/")
            .Script("oidcClientId", "marshal")
            .Script("oidc_client", "shh")
            .Script("oidcAdminGroup", "marshal-admins");

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.Equal("oidc", answers.LoginProvider);
        Assert.Equal(("https://auth.example.com/application/o/marshal/", "marshal", "marshal-admins"), (answers.OidcAuthority, answers.OidcClientId, answers.OidcAdminGroup));
        Assert.Equal("shh", answers.Secrets["oidc_client"]);
    }

    [Fact]
    public void LocalLogin_AsksNothingAboutOidc()
    {
        var prompter = new ScriptedSetupPrompter();

        new SetupWizard(prompter).Run();

        Assert.DoesNotContain(prompter.Asked, id => id.StartsWith("oidc", StringComparison.Ordinal));
    }

    [Fact]
    public void AnswersPrompter_UsesGivenAnswersAndDefaultsForTheRest()
    {
        var prompter = new AnswersPrompter(new Dictionary<string, string> { ["language"] = "de", ["trustedProxies"] = "10.0.0.0/8", ["publicDomain"] = "m.example.com" }, new Dictionary<string, string>());

        SetupAnswers answers = new SetupWizard(prompter).Run();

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

        SetupAnswers answers = new SetupWizard(prompter).Run();

        Assert.Equal("sk-from-file", answers.Secrets["anthropic_key"]);
        Assert.Empty(prompter.Missing);
    }
}
