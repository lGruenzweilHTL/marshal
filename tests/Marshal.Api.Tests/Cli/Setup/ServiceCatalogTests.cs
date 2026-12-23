using System.Collections;
using System.Net;
using System.Text;
using Marshal.Api.Configuration;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class ServiceCatalogTests
{
    // Keys the installer's other steps write (models, Home Assistant, reach, config editor, owner language, time zone, demo).
    private static readonly string[] _coreKeys = ["owner", "instance", "ha", "models", "embedding", "http", "configEditing", "demo"];

    // Keys that are no service: tuning, limits and behavior that have defaults and belong in the config editor.
    private static readonly string[] _tuning =
    [
        "memory", "agent", "tools", "voice", "confirmation", "sessions", "tasks", "aiTasks", "maintenance", "suggestions", "notifications",
        "artifacts", "recording", "telemetry", "printerSnapshots", "paths",
    ];

    private static IEnumerable<string> SchemaKeys()
    {
        var kind = (IConfigFileKind)new MarshalYamlFileKind(new ConfigSecretScanner(), new Hashtable());
        return kind.Schema("marshal.yaml")!["properties"]!.AsObject().Select(property => property.Key);
    }

    [Fact]
    public void EveryRootKeyOfTheSchema_IsAServiceACoreKeyOrTuning()
    {
        HashSet<string> known = [.. _coreKeys, .. _tuning, .. SetupServices.All.SelectMany(service => service.ConfigKeys)];

        string[] missing = [.. SchemaKeys().Where(key => !known.Contains(key))];

        Assert.True(missing.Length == 0, $"Add a service (or list as core or tuning in this test) for: {string.Join(", ", missing)}");
    }

    [Fact]
    public void EveryKeyOfAService_IsInTheSchema()
    {
        HashSet<string> schema = [.. SchemaKeys()];

        string[] unknown = [.. SetupServices.All.SelectMany(service => service.ConfigKeys).Where(key => !schema.Contains(key))];

        Assert.Empty(unknown);
    }

    [Fact]
    public void ServiceIds_AreUnique_AndEveryServiceHasADocsLink()
    {
        Assert.Equal(SetupServices.All.Count, SetupServices.All.Select(service => service.Id).Distinct().Count());
        Assert.All(SetupServices.All, service => Assert.StartsWith("https://lgruenzweilhtl.github.io/marshal/", service.DocsUrl, StringComparison.Ordinal));
    }

    [Fact]
    public void LaterServices_AskNothing_AndComeBackAtTheEnd()
    {
        ISetupService[] later = [.. SetupServices.All.Where(service => service.Later)];

        Assert.Equal(["mail", "music", "displays", "webhooks", "executors"], later.Select(service => service.Id));
        Assert.All(later, service => Assert.Empty(service.Questions));
        SetupDraft draft = new() { Services = ["music"] };
        Assert.Single(SetupServices.StillToDo(draft), item => item.Contains("guides/integrations/music", StringComparison.Ordinal));
    }

    [Fact]
    public void TheList_ShowsLaterServicesWithTheirLink()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("haUrl", "http://ha.lan:8123").Script("ha_token", "t");

        new SetupWizard(prompter, SetupProbes.None).Run();

        Assert.Contains(prompter.Notes, note => note.Text.Contains("guides/integrations/mail", StringComparison.Ordinal));
        SetupMultiQuestion question = prompter.ManyQuestions["services"];
        Assert.Contains(question.Choices, choice => choice.Value == "mail" && choice.Label.Contains("later", StringComparison.Ordinal));
    }

    [Fact]
    public void Sonarr_NeedsSeerr_SoSeerrIsTickedWithIt()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.lan:8123").Script("ha_token", "t")
            .Script("services", "sonarr")
            .Script("seerrUrl", "http://seerr.lan").Script("seerr_api_key", "a")
            .Script("sonarrUrl", "http://sonarr.lan").Script("sonarr_api_key", "b");

        SetupDraft draft = new SetupWizard(prompter, SetupProbes.None).Run();

        Assert.Equal(["seerr", "sonarr"], draft.Services);
        Assert.Contains(prompter.Notes, note => note.Text.Contains("needs Media requests (Seerr)", StringComparison.Ordinal));
    }

    private sealed class Stub(Func<HttpRequestMessage, (HttpStatusCode, string)> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            (HttpStatusCode status, string body) = answer(request);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static ServiceAnswers Answers(params (string Key, string Value)[] values)
    {
        var answers = new ServiceAnswers();
        foreach ((string key, string value) in values)
            answers.Set(key, value);
        return answers;
    }

    [Fact]
    public async Task CalDav_SendsPropfindWithBasicLogin_AndRefusedLoginWarns()
    {
        var ok = new Stub(_ => ((HttpStatusCode)207, "<multistatus/>"));
        var refused = new Stub(_ => (HttpStatusCode.Unauthorized, ""));
        var draft = new SetupDraft();
        draft.Secrets["caldav_home"] = "pw";
        ServiceAnswers account = Answers(("caldavAccount", "home"), ("caldavUrl", "https://cloud.example.org/remote.php/dav/"), ("caldavUser", "me"));

        ProbeResult good = await new CalDavService().Probe(draft, account, new SetupHttp(ok), CancellationToken.None);
        ProbeResult bad = await new CalDavService().Probe(draft, account, new SetupHttp(refused), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, good.Status);
        Assert.Equal("PROPFIND", ok.Requests.Single().Method.Method);
        Assert.Equal("Basic " + Convert.ToBase64String("me:pw"u8.ToArray()), ok.Requests.Single().Headers.Authorization!.ToString());
        Assert.Equal(ProbeStatus.Warning, bad.Status);
    }

    [Fact]
    public void CalDav_TwoAccounts_AndNoPasswordInConfig()
    {
        SetupDraft draft = Draft();
        draft.Services.Add("caldav");
        foreach ((string name, string secret) in new[] { ("home", "pw1"), ("work", "pw2") })
        {
            ServiceAnswers item = Answers(("caldavAccount", name), ("caldavUrl", "https://cloud.example.org/dav/"), ("caldavUser", "me"));
            item.SecretNames.Add("caldav_" + name);
            draft.Secrets["caldav_" + name] = secret;
            draft.Data("caldav").Items.Add(item);
        }

        string yaml = RenderConfig(draft);

        Assert.Contains("passwordSecret: caldav_home", yaml, StringComparison.Ordinal);
        Assert.Contains("passwordSecret: caldav_work", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("pw1", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void CalDav_PlainHttpOverTheInternet_IsRefused()
    {
        Assert.NotNull(ServiceInput.HttpsOrLocalHttp("http://cloud.example.org/dav/"));
        Assert.Null(ServiceInput.HttpsOrLocalHttp("http://nas.lan/dav/"));
        Assert.Null(ServiceInput.HttpsOrLocalHttp("https://cloud.example.org/dav/"));
    }

    [Fact]
    public void GitHub_SeveralRepositories_OneToken()
    {
        SetupDraft draft = Draft();
        draft.Services.Add("github");
        draft.Secrets["github_pat"] = "ghp";
        ServiceAnswers first = Answers(("githubRepo", "me/homelab"), ("githubId", "homelab"));
        first.SecretNames.Add("github_pat");
        draft.Data("github").Items.Add(first);
        draft.Data("github").Items.Add(Answers(("githubRepo", "me/marshal"), ("githubId", "marshal")));

        string yaml = RenderConfig(draft);

        Assert.Contains("tokenSecret: github_pat", yaml, StringComparison.Ordinal);
        Assert.Contains("homelab: me/homelab", yaml, StringComparison.Ordinal);
        Assert.Contains("marshal: me/marshal", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GitHub_Probe_ListsPullsWithTheToken()
    {
        var stub = new Stub(_ => (HttpStatusCode.OK, "[]"));
        var draft = new SetupDraft();
        draft.Secrets["github_pat"] = "ghp";

        ProbeResult result = await new GitHubService().Probe(draft, Answers(("githubRepo", "me/homelab"), ("githubId", "homelab")), new SetupHttp(stub), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, result.Status);
        Assert.Contains("/repos/me/homelab/pulls", stub.Requests.Single().RequestUri!.AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Proxmox_SendsTheTokenHeader_AndTheFingerprintIsPinned()
    {
        var stub = new Stub(_ => (HttpStatusCode.OK, """{"data":{"version":"8.3"}}"""));
        var draft = new SetupDraft();
        draft.Secrets["proxmox_token"] = "uuid";
        string fingerprint = new('A', 64);
        string pinnedWith = "";
        var http = new SetupHttp(new Stub(_ => (HttpStatusCode.InternalServerError, ""))) { PinnedHandler = print => { pinnedWith = print; return stub; } };

        ProbeResult result = await new ProxmoxService().Probe(draft, Answers(("proxmoxUrl", "https://pve.lan:8006/"), ("proxmoxTokenId", "marshal@pve!marshal"), ("proxmoxFingerprint", string.Join(':', Enumerable.Range(0, 32).Select(_ => "AA")))), http, CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, result.Status);
        Assert.Equal(fingerprint, pinnedWith);
        Assert.Equal("PVEAPIToken=marshal@pve!marshal=uuid", stub.Requests.Single().Headers.GetValues("Authorization").Single());
        Assert.Equal("/api2/json/version", stub.Requests.Single().RequestUri!.AbsolutePath);
    }

    [Fact]
    public void Proxmox_FingerprintIsWrittenWithColons_BecauseTheSecretScanRejectsLongHex()
    {
        SetupDraft draft = Draft();
        draft.Services.Add("proxmox");
        ServiceAnswers a = draft.Data("proxmox");
        a.Set("proxmoxUrl", "https://pve.lan:8006/");
        a.Set("proxmoxTokenId", "marshal@pve!marshal");
        a.Set("proxmoxFingerprint", "ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12");

        string yaml = RenderConfig(draft);

        Assert.Contains("certificateFingerprint: AB:12:CD:34:EF:56:AB:12:CD:34:EF:56:AB:12:CD:34:EF:56:AB:12:CD:34:EF:56:AB:12:CD:34:EF:56:AB:12", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Proxmox_TokenId_AndFingerprint_AreChecked()
    {
        ServiceQuestion tokenId = new ProxmoxService().Questions.Single(question => question.Id == "proxmoxTokenId");

        Assert.NotNull(tokenId.Validate!("marshal"));
        Assert.Null(tokenId.Validate("marshal@pve!marshal"));
        Assert.NotNull(ServiceInput.Fingerprint("AB:CD"));
        Assert.Null(ServiceInput.Fingerprint(""));
    }

    [Fact]
    public async Task Seerr_AndSonarr_AreTestedWithTheClientsOfTheTools()
    {
        var stub = new Stub(request => request.RequestUri!.AbsolutePath.Contains("queue", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """{"records":[],"totalRecords":0}""")
            : (HttpStatusCode.OK, """{"results":[],"pageInfo":{"results":0}}"""));
        var draft = new SetupDraft();
        draft.Secrets["seerr_api_key"] = "a";
        draft.Secrets["sonarr_api_key"] = "b";

        ProbeResult seerr = await new SeerrService().Probe(draft, Answers(("seerrUrl", "http://seerr.lan")), new SetupHttp(stub), CancellationToken.None);
        ProbeResult sonarr = await new SonarrService().Probe(draft, Answers(("sonarrUrl", "http://sonarr.lan")), new SetupHttp(stub), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, seerr.Status);
        Assert.Equal(ProbeStatus.Ok, sonarr.Status);
        Assert.Contains(stub.Requests, request => request.Headers.Contains("X-Api-Key"));
    }

    [Fact]
    public async Task Jellyfin_IsOkWhenItAnswers()
    {
        var stub = new Stub(_ => (HttpStatusCode.OK, """{"ServerName":"j"}"""));

        ProbeResult result = await new JellyfinService().Probe(new SetupDraft(), Answers(("jellyfinUrl", "http://jf.lan:8096")), new SetupHttp(stub), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, result.Status);
        Assert.Equal("/System/Info/Public", stub.Requests.Single().RequestUri!.AbsolutePath);
    }

    [Fact]
    public void Notes_WriteTheRemoteAndTheBranch_AndTheTokenOnlyAsAName()
    {
        SetupDraft draft = Draft();
        draft.Services.Add("notes");
        draft.Secrets["notes_token"] = "tok-123";
        draft.Data("notes").Set("notesRemote", "https://git.example.com/me/notes.git");
        draft.Data("notes").Set("notesBranch", "main");

        string yaml = RenderConfig(draft);

        Assert.Contains("remote: https://git.example.com/me/notes.git", yaml, StringComparison.Ordinal);
        Assert.Contains("credentialSecret: notes_token", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("tok-123", yaml, StringComparison.Ordinal);
    }

    private static SetupDraft Draft() => new() { FastModel = "m", StandardModel = "m", ModelEndpoint = "http://ollama:11434", EmbeddingEndpoint = "http://ollama:11434", EmbeddingModel = "e" };

    private static string RenderConfig(SetupDraft draft)
    {
        var renderer = new SetupRenderer(new YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example"));
        return renderer.Render(draft, "1.2.3", null).Value.Single(file => file.Path == "config/marshal.yaml").Content;
    }
}
