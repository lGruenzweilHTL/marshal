using System.Net;
using System.Text;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class ServicesStepTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add($"{request.Method} {request.RequestUri!.PathAndQuery}");
            (HttpStatusCode status, string body) = answer(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static SetupDraft Draft(string reach = "lan") => new() { Reach = reach, PublicUrl = reach == "lan" ? "https://10.0.0.5:8443/" : "https://marshal.example.com/", FastModel = "m", StandardModel = "m", ModelEndpoint = "http://ollama:11434", EmbeddingEndpoint = "http://ollama:11434", EmbeddingModel = "e" };

    private static SetupHttp Http(StubHandler handler) => new(handler);

    private static ServiceAnswers Answers(params (string Key, string Value)[] values)
    {
        var answers = new ServiceAnswers();
        foreach ((string key, string value) in values)
            answers.Set(key, value);
        return answers;
    }

    [Fact]
    public async Task Searxng_ForbiddenJson_NamesSearchFormats()
    {
        var handler = new StubHandler(_ => (HttpStatusCode.Forbidden, ""));

        ProbeResult result = await new SearxngService().Probe(Draft(), Answers(("searxngUrl", "http://searx.lan:8080")), Http(handler), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains("search.formats", result.Message, StringComparison.Ordinal);
        Assert.Equal("GET /search?q=marshal&format=json", Assert.Single(handler.Requests));
    }

    [Fact]
    public async Task Searxng_JsonResults_AreOk()
    {
        var handler = new StubHandler(_ => (HttpStatusCode.OK, """{"results":[]}"""));

        ProbeResult result = await new SearxngService().Probe(Draft(), Answers(("searxngUrl", "http://searx.lan:8080")), Http(handler), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, result.Status);
    }

    [Fact]
    public async Task Sso_IssuerThatNamesItselfDifferently_Warns()
    {
        var handler = new StubHandler(_ => (HttpStatusCode.OK, """{"issuer":"https://other.example.com/"}"""));

        ProbeResult result = await new SsoService().Probe(Draft("domain"), Answers(("oidcAuthority", "https://auth.example.com/")), Http(handler), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains("differently", result.Message, StringComparison.Ordinal);
        Assert.Equal("GET /.well-known/openid-configuration", Assert.Single(handler.Requests));
    }

    [Fact]
    public async Task Sso_MatchingIssuer_IsOk_AndMissingDiscoveryWarns()
    {
        var good = new StubHandler(_ => (HttpStatusCode.OK, """{"issuer":"https://auth.example.com/app/"}"""));
        var missing = new StubHandler(_ => (HttpStatusCode.NotFound, ""));
        ServiceAnswers answers = Answers(("oidcAuthority", "https://auth.example.com/app"));

        Assert.Equal(ProbeStatus.Ok, (await new SsoService().Probe(Draft("domain"), answers, Http(good), CancellationToken.None)).Status);
        Assert.Equal(ProbeStatus.Warning, (await new SsoService().Probe(Draft("domain"), answers, Http(missing), CancellationToken.None)).Status);
    }

    [Fact]
    public void Sso_ShowsTheExactRedirectAddress_AndSaysTheFirstLoginClaimsTheOwner()
    {
        string intro = new SsoService().Intro(Draft("domain"))!;

        Assert.Contains("https://marshal.example.com/signin-oidc/oidc", intro, StringComparison.Ordinal);
        Assert.Contains("claims the owner", intro, StringComparison.Ordinal);
    }

    [Fact]
    public void Sso_IsOnlyOfferedWithADomainOrProxy()
    {
        Assert.False(new SsoService().Applies(Draft("lan")));
        Assert.True(new SsoService().Applies(Draft("domain")));
    }

    [Fact]
    public async Task FreshRss_LoginAndTagList_AreOk_AndABadLoginWarns()
    {
        var good = new StubHandler(request => request.Method == HttpMethod.Post
            ? (HttpStatusCode.OK, "SID=u/x\nAuth=u/token\n")
            : (HttpStatusCode.OK, """{"tags":[{"id":"user/-/label/News","type":"folder"}]}"""));
        var bad = new StubHandler(_ => (HttpStatusCode.Unauthorized, "Unauthorized"));
        SetupDraft draft = Draft();
        draft.Secrets["freshrss_api"] = "pw";
        ServiceAnswers answers = Answers(("freshrssUrl", "http://rss.lan"), ("freshrssUser", "me"));

        ProbeResult ok = await new FreshRssService().Probe(draft, answers, Http(good), CancellationToken.None);
        ProbeResult failed = await new FreshRssService().Probe(draft, answers, Http(bad), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, ok.Status);
        Assert.Equal(ProbeStatus.Warning, failed.Status);
    }

    [Fact]
    public void Printers_AreAddedAsManyAsTheOperatorWants_AndNoSecretLandsInConfig()
    {
        SetupDraft draft = Draft();
        draft.Services.Add("printers");
        ServiceAnswers voron = Answers(("printerName", "voron"), ("printerUrl", "http://voron.lan:7125"));
        voron.SecretNames.Add("moonraker_voron");
        draft.Secrets["moonraker_voron"] = "k";
        draft.Data("printers").Items.Add(voron);
        draft.Data("printers").Items.Add(Answers(("printerName", "ender"), ("printerUrl", "http://ender.lan:7125")));

        var renderer = new SetupRenderer(new Marshal.Core.Configuration.Editing.YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example"));
        string yaml = renderer.Render(draft, "1.2.3", null).Value.Single(file => file.Path == "config/marshal.yaml").Content;

        Assert.Contains("apiKeySecret: moonraker_voron", yaml, StringComparison.Ordinal);
        Assert.Contains("name: ender", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ServicesStep_AsksOnlyForTheTickedServices()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.lan:8123").Script("ha_token", "t")
            .Script("services", "searxng")
            .Script("searxngUrl", "http://searx.lan:8080");

        SetupDraft draft = new SetupWizard(prompter, SetupProbes.None).Run();

        Assert.Contains("searxng", draft.Services);
        Assert.Equal("http://searx.lan:8080/", draft.Data("searxng").Get("searxngUrl").TrimEnd('/') + "/");
        Assert.DoesNotContain("freshrssUrl", prompter.Asked);
    }

    [Fact]
    public void ServicesStep_NamesEveryLaterServiceOnItsOwnLine()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.lan:8123").Script("ha_token", "t")
            .Script("services", "none");

        new SetupWizard(prompter, SetupProbes.None).Run();

        string[] later = [.. SetupServices.All.Where(service => service.Later).Select(service => service.Name)];
        Assert.NotEmpty(later);
        Assert.All(later, name => Assert.Single(prompter.Notes, note => note.Text.StartsWith(name + ":", StringComparison.Ordinal) && note.Text.Contains("https://", StringComparison.Ordinal)));
    }
}
