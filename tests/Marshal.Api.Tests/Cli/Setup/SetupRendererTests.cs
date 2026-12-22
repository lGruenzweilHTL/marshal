using System.Collections;
using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;
using Microsoft.Extensions.Configuration;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class SetupRendererTests
{
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");

    private static Dictionary<string, SetupFile> Render(SetupDraft answers, string version = "1.2.3", string? updateScript = "#!/bin/sh\necho update\n")
    {
        var renderer = new SetupRenderer(new YamlTextPatcher(), _example);
        Result<IReadOnlyList<SetupFile>> files = renderer.Render(answers, version, updateScript);
        Assert.True(files.IsSuccess, files.IsFailure ? files.Error.Message : "");
        return files.Value.ToDictionary(file => file.Path);
    }

    private static IConfiguration Configuration(Dictionary<string, SetupFile> files) =>
        MarshalConfiguration.FromText(files["config/marshal.yaml"].Content, new Hashtable());

    private static SetupDraft Ollama() => new() { FastModel = "qwen3:8b", StandardModel = "qwen3:30b", ModelEndpoint = "http://ollama:11434", EmbeddingEndpoint = "http://ollama:11434", EmbeddingModel = "bge-m3" };

    [Fact]
    public void Config_StartsFromTheExampleAndKeepsItsComments()
    {
        Dictionary<string, SetupFile> files = Render(Ollama() with { Language = "de" });

        string yaml = files["config/marshal.yaml"].Content;
        Assert.StartsWith("# Marshal instance configuration.", yaml, StringComparison.Ordinal);
        Assert.Contains("# 3D printers via Moonraker (optional).", yaml, StringComparison.Ordinal);
        Assert.Contains("# ha:\n#   url: http://homeassistant.local:8123", yaml, StringComparison.Ordinal);
        Assert.Equal("de", Configuration(files)["owner:language"]);
    }

    [Fact]
    public void Install_HasNoExampleSatellitesAndNoExampleTasks()
    {
        Dictionary<string, SetupFile> files = Render(Ollama());

        Assert.DoesNotContain(files.Keys, path => path.StartsWith("config/tasks/", StringComparison.Ordinal));
        Assert.Contains("config/satellites.yaml", files.Keys);
        Assert.All(files["config/satellites.yaml"].Content.Split('\n').Where(line => line.Contains("assist_satellite.", StringComparison.Ordinal)), line => Assert.StartsWith("#", line, StringComparison.Ordinal));
    }

    [Fact]
    public void Config_TimeZone_IsHomeAssistantsElseTheHostsElseNone()
    {
        Assert.Equal("Europe/Vienna", Configuration(Render(Ollama() with { HaTimeZone = "Europe/Vienna", HostTimeZone = "America/New_York" }))["instance:timeZone"]);
        Assert.Equal("America/New_York", Configuration(Render(Ollama() with { HostTimeZone = "America/New_York" }))["instance:timeZone"]);
        Assert.Null(Configuration(Render(Ollama()))["instance:timeZone"]);
        Assert.Null(Configuration(Render(Ollama() with { HostTimeZone = "Not/AZone" }))["instance:timeZone"]);
    }

    [Fact]
    public void Config_ModelAnswersAreFilledIn()
    {
        Dictionary<string, SetupFile> files = Render(Ollama() with { FastModel = "qwen3:4b", EmbeddingModel = "nomic" });

        IConfiguration config = Configuration(files);
        Assert.Equal("qwen3:4b", config["models:fast:model"]);
        Assert.Equal("ollama", config["models:fast:provider"]);
        Assert.Equal("http://ollama:11434", config["models:standard:endpoint"]);
        Assert.Equal("nomic", config["embedding:model"]);
    }

    [Fact]
    public void Config_Anthropic_RefersToTheKeyByNameAndDropsTheEndpoint()
    {
        SetupDraft answers = Ollama() with
        {
            Provider = "anthropic",
            ModelEndpoint = "",
            FastModel = "claude-haiku-5-5",
            StandardModel = "claude-sonnet-5-5",
            Secrets = new Dictionary<string, string> { ["anthropic_key"] = "sk-ant-123" },
        };

        Dictionary<string, SetupFile> files = Render(answers);

        IConfiguration config = Configuration(files);
        Assert.Equal("anthropic", config["models:standard:provider"]);
        Assert.Equal("anthropic_key", config["models:standard:apiKeySecret"]);
        Assert.Null(config["models:standard:endpoint"]);
        Assert.Equal("ollama", config["embedding:provider"]);
        Assert.Equal("sk-ant-123", files["secrets/anthropic_key"].Content);
        Assert.Contains("      - anthropic_key", files["compose.yaml"].Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Config_HomeAssistant_NamesTheTokenSecretAndPointsTheMcpServerAtIt()
    {
        SetupDraft answers = Ollama() with { HaUrl = "http://ha.local:8123", Secrets = new Dictionary<string, string> { ["ha_token"] = "tok-123" } };

        Dictionary<string, SetupFile> files = Render(answers);

        IConfiguration config = Configuration(files);
        Assert.Equal("http://ha.local:8123", config["ha:url"]);
        Assert.Equal("ha_token", config["ha:tokenSecret"]);
        Assert.Contains("url: http://ha.local:8123/api/mcp/assist", files["config/mcp/ha.yaml"].Content, StringComparison.Ordinal);
    }

    [Fact]
    public void ExampleHaMcpFile_UsesTheExposedOnlyAddress()
    {
        string example = File.ReadAllText(Path.Combine(_example, "mcp", "ha.yaml"));

        Assert.Contains("url: http://homeassistant.local:8123/api/mcp/assist", example, StringComparison.Ordinal);
    }

    [Fact]
    public void Config_WithoutHomeAssistant_HasNoMcpServerFile()
    {
        Dictionary<string, SetupFile> files = Render(Ollama());

        Assert.DoesNotContain("config/mcp/ha.yaml", files.Keys);
        Assert.Null(Configuration(files)["ha:url"]);
    }

    private static void SetSso(SetupDraft draft, string authority, string group)
    {
        draft.Data("sso").Set("oidcAuthority", authority);
        draft.Data("sso").Set("oidcClientId", "marshal");
        draft.Data("sso").Set("oidcAdminGroup", group);
    }

    [Fact]
    public void Config_NeverContainsASecretValue()
    {
        SetupDraft answers = Ollama() with
        {
            HaUrl = "http://ha.local:8123",
            Reach = "domain",
            PublicUrl = "https://marshal.example.com/",
            Services = ["sso"],
            Secrets = new Dictionary<string, string> { ["ha_token"] = "tok-123", ["oidc_client"] = "oidc-456" },
        };
        SetSso(answers, "https://auth.example.com/", "admins");

        Dictionary<string, SetupFile> files = Render(answers);

        foreach (SetupFile file in files.Values.Where(file => file.Path.StartsWith("config/", StringComparison.Ordinal)))
        {
            Assert.DoesNotContain("tok-123", file.Content, StringComparison.Ordinal);
            Assert.DoesNotContain("oidc-456", file.Content, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Secrets_AreOneFilePerSecretWithModeSixHundredOwnedByTheApplication()
    {
        SetupDraft answers = Ollama() with { HaUrl = "http://ha.local:8123", Secrets = new Dictionary<string, string> { ["ha_token"] = "tok-123" } };

        Dictionary<string, SetupFile> files = Render(answers);

        SetupFile secret = files["secrets/ha_token"];
        Assert.Equal("tok-123", secret.Content);
        Assert.Equal(Private, secret.Mode);
        Assert.Equal(SetupFileOwner.Application, secret.Owner);
        Assert.Equal(1, files.Keys.Count(path => path.StartsWith("secrets/", StringComparison.Ordinal)));
        Assert.Equal("ha_token", Configuration(files)["ha:tokenSecret"]);
    }

    [Fact]
    public void Config_AndComposeAreOwnedByTheOperator()
    {
        Dictionary<string, SetupFile> files = Render(Ollama() with { ConfigEditor = false });

        Assert.All(files.Values.Where(file => !file.Path.StartsWith("secrets/", StringComparison.Ordinal)), file => Assert.Equal(SetupFileOwner.Operator, file.Owner));
        Assert.Contains("config/risk.yaml", files.Keys);
        Assert.Contains("config/templates/briefing.md", files.Keys);
        Assert.Contains("config/skills/house-status/SKILL.md", files.Keys);
    }

    [Fact]
    public void Compose_PinsTheVersionAndWiresConfigDataAndSecrets()
    {
        SetupDraft answers = Ollama() with { HaUrl = "http://ha.local:8123", Secrets = new Dictionary<string, string> { ["ha_token"] = "tok-123" } };

        string compose = Render(answers)["compose.yaml"].Content;

        Assert.Contains("image: ghcr.io/lgruenzweilhtl/marshal:1.2.3\n", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("marshal:latest", compose, StringComparison.Ordinal);
        Assert.Contains("      - ./config:/config:rw\n", compose, StringComparison.Ordinal);
        Assert.Contains("      - marshal-data:/data\n", compose, StringComparison.Ordinal);
        Assert.Contains("      - ha_token\n", compose, StringComparison.Ordinal);
        Assert.Contains("  ha_token:\n    file: ./secrets/ha_token\n", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("tok-123", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_VersionWithBuildMetadata_IsPinnedWithoutIt()
    {
        string compose = Render(Ollama(), version: "0.2.0+abc123")["compose.yaml"].Content;

        Assert.Contains("marshal:0.2.0\n", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_StartsOllamaOnlyWhenTheAnswersPointAtIt()
    {
        string local = Render(Ollama())["compose.yaml"].Content;
        string external = Render(Ollama() with { ModelEndpoint = "http://10.0.0.9:11434", EmbeddingEndpoint = "http://10.0.0.9:11434" })["compose.yaml"].Content;

        Assert.Contains("  ollama:\n", local, StringComparison.Ordinal);
        Assert.Contains("    depends_on:\n      - ollama\n", local, StringComparison.Ordinal);
        Assert.DoesNotContain("ollama/ollama", external, StringComparison.Ordinal);
        Assert.DoesNotContain("ollama-models", external, StringComparison.Ordinal);
    }

    [Fact]
    public void Config_DomainProxiesAndOidc_AreWritten()
    {
        SetupDraft answers = Ollama() with
        {
            Reach = "proxy",
            PublicUrl = "https://marshal.example.com/",
            TrustedProxies = ["172.18.0.0/16", "10.0.0.5"],
            Services = ["sso"],
            Secrets = new Dictionary<string, string> { ["oidc_client"] = "s" },
        };
        SetSso(answers, "https://auth.example.com/application/o/marshal/", "marshal-admins");

        IConfiguration config = Configuration(Render(answers));

        Assert.Equal("172.18.0.0/16", config["http:trustedProxies:0"]);
        Assert.Equal("10.0.0.5", config["http:trustedProxies:1"]);
        Assert.Equal("https://marshal.example.com/", config["notifications:publicUrl"]);
        Assert.Equal("local", config["auth:providers:0:type"]);
        Assert.Equal("oidc", config["auth:providers:1:type"]);
        Assert.Equal("https://auth.example.com/application/o/marshal/", config["auth:providers:1:authority"]);
        Assert.Equal("oidc_client", config["auth:providers:1:clientCredentialSecret"]);
        Assert.Equal("admin", config["auth:providers:1:roleMappings:marshal-admins"]);
        Assert.Null(config["auth:providers:2:type"]);
    }

    [Fact]
    public void Config_LocalLoginWithDomain_SetsTheRelyingPartyDomain()
    {
        IConfiguration config = Configuration(Render(Ollama() with { PublicUrl = "https://marshal.example.com/", ServerDomain = "marshal.example.com" }));

        Assert.Equal("local", config["auth:providers:0:type"]);
        Assert.Equal("marshal.example.com", config["auth:providers:0:serverDomain"]);
    }

    [Fact]
    public void Config_DemoAndSearxng_AreEnabled()
    {
        SetupDraft draft = Ollama() with { Demo = true, Services = ["searxng"] };
        draft.Data("searxng").Set("searxngUrl", "http://searx.lan:8080");
        IConfiguration config = Configuration(Render(draft));

        Assert.Equal("True", config["demo:enabled"], ignoreCase: true);
        Assert.Equal("http://searx.lan:8080", config["web:searxng:url"]);
    }

    [Fact]
    public void UpdateScript_IsExecutableAndOnlyWrittenWhenGiven()
    {
        Dictionary<string, SetupFile> with = Render(Ollama());
        Dictionary<string, SetupFile> without = Render(Ollama(), updateScript: null);

        Assert.Equal("#!/bin/sh\necho update\n", with["update.sh"].Content);
        Assert.True(with["update.sh"].Mode.HasFlag(UnixFileMode.UserExecute));
        Assert.DoesNotContain("update.sh", without.Keys);
    }

    [Fact]
    public void UpdateScript_VersionPlaceholderIsFilledIn()
    {
        Dictionary<string, SetupFile> files = Render(Ollama(), updateScript: "MARSHAL_VERSION=__VERSION__\n");

        Assert.Equal("MARSHAL_VERSION=1.2.3\n", files["update.sh"].Content);
    }

    [Fact]
    public void Install_KeepsExistingFilesUnlessConfirmedOrForced()
    {
        Dictionary<string, SetupFile> files = Render(Ollama());
        var writer = new InMemorySetupWriter();
        writer.Write(new SetupFile("config/marshal.yaml", "mine", SetupFileOwner.Operator, UnixFileMode.None), overwrite: true);
        writer.Write(new SetupFile("compose.yaml", "mine", SetupFileOwner.Operator, UnixFileMode.None), overwrite: true);
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("overwrite:compose.yaml", "y");

        SetupOutcome outcome = new SetupInstaller(writer, prompter, force: false).Install([.. files.Values]);

        Assert.Equal("mine", writer.Files["config/marshal.yaml"].Content);
        Assert.NotEqual("mine", writer.Files["compose.yaml"].Content);
        Assert.Contains("config/marshal.yaml", outcome.Kept);
        Assert.Contains("compose.yaml", outcome.Written);
        Assert.Contains("config/risk.yaml", outcome.Written);
    }

    [Fact]
    public void Install_Force_OverwritesWithoutAsking()
    {
        Dictionary<string, SetupFile> files = Render(Ollama());
        var writer = new InMemorySetupWriter();
        writer.Write(new SetupFile("config/marshal.yaml", "mine", SetupFileOwner.Operator, UnixFileMode.None), overwrite: true);
        var prompter = new ScriptedSetupPrompter();

        SetupOutcome outcome = new SetupInstaller(writer, prompter, force: true).Install([.. files.Values]);

        Assert.NotEqual("mine", writer.Files["config/marshal.yaml"].Content);
        Assert.Empty(outcome.Kept);
        Assert.Empty(prompter.Asked);
    }
}
