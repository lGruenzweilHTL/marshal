using System.Collections;
using Marshal.Abstractions.Configuration;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Hosting;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;
using Microsoft.AspNetCore.Builder;

namespace Marshal.Api.Tests.Cli.Setup;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class SetupValidatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-validate-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(SetupDraft answers)
    {
        Marshal.Abstractions.Result<IReadOnlyList<SetupFile>> files = new SetupRenderer(new YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example"), Path.Combine(AppContext.BaseDirectory, "templates", "plugins")).Render(answers, "1.2.3", null);
        var writer = new FileSetupWriter(_root, null, ImageUser.Fallback, (_, _, _) => true);
        foreach (SetupFile file in files.Value)
            Assert.True(writer.Write(file, overwrite: true).IsSuccess);
    }

    private static readonly HostFacts _facts = new() { Address = "10.0.0.35", Name = "claude-dev", TimeZone = "Europe/Vienna", Networks = [new DockerNetwork("proxy", "172.20.0.0/16")] };

    public static TheoryData<string, string[]> WizardPaths => new()
    {
        { "defaults", [] },
        { "anthropic", ["provider=anthropic", "anthropic_key=sk"] },
        { "openai-compatible", ["provider=openai-compatible", "modelEndpoint=http://llama:8080/v1", "openai_key=k"] },
        { "openai-compatible with other embeddings", ["provider=openai-compatible", "modelEndpoint=http://llama:8080/v1", "openai_key=k", "embeddingSource=other", "embeddingProvider=openai-compatible", "embeddingEndpoint=http://embed:8081/v1", "embedding_key=e"] },
        { "anthropic with another ollama", ["provider=anthropic", "anthropic_key=sk", "embeddingSource=other", "embeddingEndpoint=http://10.0.0.9:11434"] },
        { "home assistant", ["haUrl=http://ha.local:8123", "ha_token=t"] },
        { "lan", ["hostAddress=10.0.0.35", "httpsPort=9443"] },
        { "domain with caddy", ["reach=domain", "publicDomain=marshal.example.com"] },
        { "proxy on the host", ["reach=proxy", "publicDomain=marshal.example.com", "proxyLocation=host"] },
        { "proxy in a container", ["reach=proxy", "publicDomain=marshal.example.com", "proxyLocation=container", "proxyNetwork=proxy"] },
        { "proxy on another machine", ["reach=proxy", "publicDomain=https://m.example.com/marshal/", "proxyLocation=machine", "proxyAddress=172.18.0.0/16,10.0.0.5"] },
        { "localhost services", ["haUrl=http://localhost:8123", "ha_token=t", "modelEndpoint=http://127.0.0.1:11434"] },
        { "sso", ["reach=domain", "publicDomain=marshal.example.com", "services=sso", "oidcAuthority=https://auth.example.com/application/o/marshal/", "oidcClientId=marshal", "oidc_client=s", "oidcAdminGroup=admins"] },
        { "sso with a proxy", ["reach=proxy", "publicDomain=marshal.example.com", "proxyLocation=host", "services=sso", "oidcAuthority=https://auth.example.com/application/o/marshal/", "oidc_client=s"] },
        { "demo", ["demo=y"] },
        { "searxng", ["services=searxng", "searxngUrl=http://searx.lan:8080"] },
        { "searxng with an auth header", ["services=searxng", "searxngUrl=http://localhost:8080", "searxng_auth=Bearer x"] },
        { "freshrss", ["services=freshrss", "freshrssUrl=http://freshrss.lan", "freshrssUser=lukas", "freshrss_api=pw"] },
        { "two printers", ["services=printers", "printerName=voron", "printerUrl=http://voron.lan:7125", "moonraker_voron=k", "printersMore=y", "printerName=ender", "printerUrl=http://ender.lan:7125", "printersMore=n"] },
        { "caldav, two accounts", ["services=caldav", "caldavAccount=home", "caldavUrl=https://cloud.example.org/remote.php/dav/", "caldavUser=me", "caldav_home=pw", "caldavMore=y", "caldavAccount=work", "caldavUrl=http://nas.lan/dav/", "caldavUser=me", "caldav_work=pw2", "caldavMore=n"] },
        { "notes", ["services=notes", "notesRemote=https://git.example.com/me/notes.git", "notesBranch=main", "notes_token=tok"] },
        { "notes without a token", ["services=notes", "notesRemote=https://git.example.com/me/notes.git", "notesBranch=main"] },
        { "media", ["services=seerr,sonarr,radarr,jellyfin", "seerrUrl=https://seerr.lan/", "seerr_api_key=a", "sonarrUrl=http://sonarr.lan", "sonarr_api_key=b", "radarrUrl=http://radarr.lan", "radarr_api_key=c", "jellyfinUrl=http://jf.lan:8096"] },
        { "github, two repositories", ["services=github", "githubRepo=me/homelab", "githubId=homelab", "github_pat=ghp", "githubMore=y", "githubRepo=me/marshal", "githubId=marshal", "githubMore=n"] },
        { "proxmox with a fingerprint", ["services=proxmox", "proxmoxUrl=https://pve.lan:8006/", "proxmoxTokenId=marshal@pve!marshal", "proxmox_token=uuid", $"proxmoxFingerprint={new string('A', 64)}"] },
        { "mcp servers", ["services=mcp", "mcpId=search", "mcpUrl=http://search.lan:3000/mcp", "mcpDescription=Web search", "mcp_search=tok", "mcpMore=y", "mcpId=wiki", "mcpUrl=https://wiki.example.com/mcp", "mcpMore=n"] },
        { "plugin quickstart", ["services=plugin"] },
        { "services that come later", ["services=mail,music,displays,webhooks,executors"] },
        { "german, external ollama", ["language=de", "modelEndpoint=http://10.0.0.9:11434"] },
    };

    [Theory]
    [MemberData(nameof(WizardPaths))]
    public void EveryWizardPath_ProducesAConfigurationTheStartupStageAccepts(string path, string[] script)
    {
        var prompter = new ScriptedSetupPrompter();
        foreach (IGrouping<string, string> answers in script.Select(entry => entry.Split('=', 2)).GroupBy(parts => parts[0], parts => parts[1]))
            prompter.Script(answers.Key, [.. answers]);

        Write(new SetupWizard(prompter, host: _facts).Run());

        IReadOnlyList<StartupError> errors = new SetupValidator().Validate(_root);
        Assert.True(errors.Count == 0, $"{path}: {string.Join("; ", errors)}");
    }

    [Fact]
    public void BrokenConfig_ReportsTheSameErrorsAsTheStartupStage_WithTheKey()
    {
        Write(new SetupWizard(new ScriptedSetupPrompter()).Run());
        string main = Path.Combine(_root, "config", "marshal.yaml");
        File.WriteAllText(main, File.ReadAllText(main).Replace("model: \"bge-m3\"", "model: \"\"", StringComparison.Ordinal).Replace("maxSteps: 8", "maxSteps: 0", StringComparison.Ordinal));

        IReadOnlyList<StartupError> errors = new SetupValidator().Validate(_root);

        var environment = new Hashtable
        {
            ["MARSHAL__Paths__Config"] = Path.Combine(_root, "config"),
            ["MARSHAL__Paths__Secrets"] = Path.Combine(_root, "secrets"),
            ["MARSHAL__Paths__Data"] = Path.Combine(_root, "data"),
        };
        using WebApplication app = MarshalApp.Create([], environment);
        Assert.Equal(ConfigurationStage.Check(app.Services, environment), errors);
        Assert.Contains(new StartupError("marshal.yaml", "embedding.model", "is required."), errors);
        Assert.Contains(errors, error => error is { Source: "marshal.yaml", Key: "agent.maxSteps" });
    }

    [Fact]
    public void LiteralSecretInTheConfig_IsReported()
    {
        Write(new SetupWizard(new ScriptedSetupPrompter().Script("haUrl", "http://ha.local:8123").Script("ha_token", "t")).Run());
        string main = Path.Combine(_root, "config", "marshal.yaml");
        File.WriteAllText(main, File.ReadAllText(main).Replace("tokenSecret: ha_token", "token: abc123", StringComparison.Ordinal));

        IReadOnlyList<StartupError> errors = new SetupValidator().Validate(_root);

        Assert.NotEmpty(errors);
    }

    [Fact]
    public void InvalidYaml_IsReportedAsAnError()
    {
        Write(new SetupWizard(new ScriptedSetupPrompter()).Run());
        File.WriteAllText(Path.Combine(_root, "config", "marshal.yaml"), "models: [\n");

        Assert.Contains(new SetupValidator().Validate(_root), error => error.Source == "marshal.yaml");
    }
}
