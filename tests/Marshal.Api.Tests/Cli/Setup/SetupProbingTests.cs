using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class SetupProbingTests
{
    private sealed class FakeProbe(params ProbeResult[] results) : ISetupProbe
    {
        private int _next;

        public int Calls { get; private set; }

        public List<string> Urls { get; } = [];

        public Task<ProbeResult> ProbeAsync(SetupDraft draft, CancellationToken cancellationToken)
        {
            Calls++;
            Urls.Add(draft.HaUrl.Length > 0 ? draft.HaUrl : draft.ModelEndpoint);
            ProbeResult result = results[Math.Min(_next, results.Length - 1)];
            _next++;
            return Task.FromResult(result);
        }
    }

    private static readonly ProbeResult _ok = new(ProbeStatus.Ok);
    private static ProbeResult Warning(string text) => new(ProbeStatus.Warning, text);

    private static SetupProbes Probes(FakeProbe? ha = null, FakeProbe? chat = null, FakeProbe? embedding = null) =>
        new(ha ?? new FakeProbe(_ok), chat ?? new FakeProbe(new ProbeResult(ProbeStatus.NotTestable)), embedding ?? new FakeProbe(new ProbeResult(ProbeStatus.NotTestable)));

    private static ScriptedSetupPrompter HomeAssistant(params string[] warningChoices) =>
        new ScriptedSetupPrompter().Script("haUrl", "http://ha.local:8123").Script("ha_token", "tok-secret").Script("ha", warningChoices);

    [Fact]
    public void Warning_ShowsTheTextAndContinueAcceptsTheAnswer()
    {
        var ha = new FakeProbe(Warning("Home Assistant refused the token."));
        ScriptedSetupPrompter prompter = HomeAssistant("continue");

        SetupDraft draft = new SetupWizard(prompter, Probes(ha)).Run();

        (string id, string text, bool canRetry) = Assert.Single(prompter.Warnings);
        Assert.Equal(("ha", "Home Assistant refused the token.", true), (id, text, canRetry));
        Assert.Equal(1, ha.Calls);
        Assert.Equal("http://ha.local:8123", draft.HaUrl);
    }

    [Fact]
    public void Retry_TestsAgain_AndOkEndsTheWarnings()
    {
        var ha = new FakeProbe(Warning("not yet"), _ok);
        ScriptedSetupPrompter prompter = HomeAssistant("retry");

        new SetupWizard(prompter, Probes(ha)).Run();

        Assert.Equal(2, ha.Calls);
        Assert.Single(prompter.Warnings);
    }

    [Fact]
    public void Back_AtAWarning_ReturnsToTheTokenQuestionAndKeepsTheOneYouTyped()
    {
        var ha = new FakeProbe(Warning("bad token"), _ok);
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.local:8123").Script("ha_token", "tok-1", "tok-2").Script("ha", "back");

        SetupDraft draft = new SetupWizard(prompter, Probes(ha)).Run();

        Assert.Equal(["haUrl", "ha_token", "warn:ha", "ha_token"], prompter.Asked.SkipWhile(id => id != "haUrl").Take(4));
        Assert.Equal("tok-2", draft.Secrets["ha_token"]);
        Assert.Equal(2, ha.Calls);
    }

    [Fact]
    public void AnAnswerIsTestedOnce_EvenWhenTheOperatorGoesBackAndForward()
    {
        var ha = new FakeProbe(_ok);
        ScriptedSetupPrompter prompter = HomeAssistant().Script("provider", "<", "");

        new SetupWizard(prompter, Probes(ha)).Run();

        Assert.Equal(1, ha.Calls);
    }

    [Fact]
    public void AChangedAnswer_IsTestedAgain()
    {
        var ha = new FakeProbe(_ok);
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.local:8123", "http://ha2.local:8123").Script("ha_token", "t", "t")
            .Script("review", "homeAssistant", "");

        new SetupWizard(prompter, Probes(ha)).Run();

        Assert.Equal(["http://ha.local:8123", "http://ha2.local:8123"], ha.Urls);
    }

    [Fact]
    public void Demo_RunsNoProbe_AndTheTimeZoneOfHomeAssistantIsRemembered()
    {
        var ha = new FakeProbe(new ProbeResult(ProbeStatus.Ok, TimeZone: "Europe/Vienna"));

        SetupDraft real = new SetupWizard(HomeAssistant(), Probes(ha)).Run();
        Assert.Equal("Europe/Vienna", real.HaTimeZone);

        var none = new FakeProbe(_ok);
        SetupDraft demo = new SetupWizard(new ScriptedSetupPrompter().Script("demo", "y"), Probes(none)).Run();
        Assert.Equal(0, none.Calls);
        Assert.Equal("", demo.HaTimeZone);
    }

    [Fact]
    public void ChatServerWarning_ForARefusedKey_OffersContinueTryAgainAndBack()
    {
        var chat = new FakeProbe(Warning("The server refused the API key."));
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("provider", "anthropic").Script("anthropic_key", "sk-secret").Script("models", "continue");

        new SetupWizard(prompter, Probes(chat: chat)).Run();

        Assert.Equal(("models", "The server refused the API key.", true), Assert.Single(prompter.Warnings));
        Assert.DoesNotContain(prompter.Warnings, warning => warning.Text.Contains("sk-secret", StringComparison.Ordinal));
    }

    [Fact]
    public void NotTestable_SaysNothing()
    {
        ScriptedSetupPrompter prompter = new();

        new SetupWizard(prompter, Probes()).Run();

        Assert.Empty(prompter.Warnings);
        Assert.DoesNotContain(prompter.Notes, note => note.Kind != SetupNoteKind.Info);
    }

    [Fact]
    public void Localhost_IsRewrittenForEveryUrlQuestion_WithANote()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://localhost:8123").Script("ha_token", "t")
            .Script("modelEndpoint", "http://127.0.0.1:11434")
            .Script("services", "searxng").Script("searxngUrl", "http://[::1]:8888");

        SetupDraft draft = new SetupWizard(prompter, Probes()).Run();

        Assert.Equal("http://host.docker.internal:8123/", draft.HaUrl);
        Assert.Equal("http://host.docker.internal:11434/", draft.ModelEndpoint);
        Assert.Equal("http://host.docker.internal:11434/", draft.EmbeddingEndpoint);
        Assert.Equal("http://host.docker.internal:8888/", draft.Data("searxng").Get("searxngUrl"));
        Assert.True(draft.UsesHostGateway);
        Assert.Equal(3, prompter.Notes.Count(note => note.Kind == SetupNoteKind.Info && note.Text.Contains("host.docker.internal", StringComparison.Ordinal)));
    }

    [Fact]
    public void Localhost_IsRewrittenForTheEmbeddingServerToo()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("provider", "anthropic").Script("anthropic_key", "k").Script("embeddingSource", "other").Script("embeddingEndpoint", "http://localhost:11434");

        SetupDraft draft = new SetupWizard(prompter, Probes()).Run();

        Assert.Equal("http://host.docker.internal:11434/", draft.EmbeddingEndpoint);
    }

    [Fact]
    public void WithoutLocalhost_NothingNeedsTheHostGateway()
    {
        SetupDraft draft = new SetupWizard(new ScriptedSetupPrompter(), Probes()).Run();

        Assert.False(draft.UsesHostGateway);
    }

    [Fact]
    public void ProbeIsGivenTheRewrittenAddress()
    {
        var ha = new FakeProbe(_ok);

        new SetupWizard(new ScriptedSetupPrompter().Script("haUrl", "http://localhost:8123").Script("ha_token", "t"), Probes(ha)).Run();

        Assert.Equal(["http://host.docker.internal:8123/"], ha.Urls);
    }
}
