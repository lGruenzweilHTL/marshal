using Marshal.Abstractions;
using Marshal.Abstractions.Secrets;
using Marshal.Core.Configuration;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Settings;
using Marshal.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Marshal.Plugins.Tests.Settings;

public sealed class PluginSettingsTests : IDisposable
{
    private static readonly string _fingerprint = string.Join(':', Enumerable.Repeat("aB", 32));

    private readonly TemporaryDirectory _config = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _config.Dispose();

    [Fact]
    public void Values_TypedWithDefaults()
    {
        PluginConfiguration configuration = Resolve($$"""
            plugins:
              sunshade:
                connections:
                  api: { url: "http://shades.lan/base", authSecret: sunshade_token }
                  secure: { url: "https://secure.lan/", certificateFingerprint: "{{_fingerprint}}", username: marshal, authSecret: other }
                settings: { zone: garden, floors: 3, dark: true }
            """);

        Assert.Empty(configuration.Problems);
        Assert.Empty(configuration.Missing);
        Assert.True(configuration.Enabled);
        Assert.Equal(("garden", 3L, true, 40.0), (configuration.Settings["zone"].GetString(), configuration.Settings["floors"].GetInt64(), configuration.Settings["dark"].GetBoolean(), configuration.Settings["maxWind"].GetDouble()));
        PluginConnectionConfiguration api = configuration.Connections["api"];
        Assert.Equal((new Uri("http://shades.lan/base/"), "sunshade_token"), (api.Url, api.Secret?.Value));
        PluginConnectionConfiguration secure = configuration.Connections["secure"];
        Assert.Equal(("marshal", new string('A', 1) + "B"), (secure.Username, secure.CertificateFingerprint![..2]));
        Assert.Equal(64, secure.CertificateFingerprint.Length);
        Assert.Equal(new Uri("https://api.example/v1/"), configuration.Connections["weather"].Url);
    }

    [Fact]
    public void NothingSet_NamesEveryMissingKey()
    {
        PluginConfiguration configuration = Resolve("");

        Assert.Equal(
            ["connections.api.url", "connections.api.authSecret", "connections.secure.url", "connections.secure.authSecret", "connections.secure.username", "settings.zone"],
            configuration.Missing);
        Assert.Empty(configuration.Problems);
    }

    [Fact]
    public void Disabled_Kept()
    {
        Assert.False(Resolve("plugins:\n  sunshade:\n    enabled: false\n").Enabled);
    }

    [Theory]
    [InlineData("settings: { floors: two }", "plugins.sunshade.settings.floors")]
    [InlineData("settings: { colour: red }", "plugins.sunshade.settings.colour")]
    [InlineData("connections: { cloud: { url: \"https://x.example/\" } }", "plugins.sunshade.connections.cloud")]
    [InlineData("connections: { weather: { url: \"https://x.example/\" } }", "plugins.sunshade.connections.weather.url")]
    [InlineData("connections: { weather: { authSecret: token_a } }", "plugins.sunshade.connections.weather.authSecret")]
    [InlineData("connections: { api: { username: me } }", "plugins.sunshade.connections.api.username")]
    public void DoesNotFitTheManifest_ProblemNamesTheKey(string line, string path)
    {
        PluginProblem problem = Assert.Single(Resolve($"plugins:\n  sunshade:\n    {line}\n").Problems);

        Assert.Equal(("plugins.yaml", path), (problem.File, problem.Path));
    }

    [Fact]
    public void FingerprintWithoutTls_Rejected()
    {
        PluginProblem problem = Assert.Single(Resolve($"plugins:\n  sunshade:\n    connections:\n      api: {{ url: \"http://shades.lan/\", certificateFingerprint: \"{_fingerprint}\" }}\n").Problems);

        Assert.Equal("plugins.sunshade.connections.api.certificateFingerprint", problem.Path);
    }

    [Theory]
    [InlineData("plugins: [", "plugins.yaml")]
    [InlineData("plugin: {}", "plugins.yaml")]
    [InlineData("plugins: { Bad-Id: {} }", "plugins.Bad-Id")]
    [InlineData("plugins: { sunshade: { connections: { api: { url: shades.lan } } } }", "plugins.sunshade.connections.api.url")]
    [InlineData("plugins: { sunshade: { connections: { api: { certificateFingerprint: \"AB:CD\" } } } }", "plugins.sunshade.connections.api.certificateFingerprint")]
    [InlineData("plugins: { sunshade: { connections: { api: { authSecret: \"My Token\" } } } }", "plugins.sunshade.connections.api.authSecret")]
    [InlineData("plugins: { proxmox: { enabled: false } }", "proxmox section of marshal.yaml")]
    public void InvalidFile_FailsTheFirstLoad(string yaml, string expected)
    {
        Write(yaml);

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => Load());

        Assert.Contains(expected, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BrokenReload_KeepsTheOldValues()
    {
        Write("plugins:\n  sunshade:\n    settings: { zone: garden }\n");
        using YamlConfigFile<PluginsFile> file = Load();
        var settings = new YamlPluginSettings(file);
        int changes = 0;
        using IDisposable subscription = settings.OnChange(() => changes++);

        Write("plugins: [");
        Result reload = file.Reload();

        Assert.True(reload.IsFailure);
        Assert.Contains("plugins.yaml", file.LastError, StringComparison.Ordinal);
        Assert.Equal("garden", settings.Find("sunshade")!.Settings["zone"]);

        Write("plugins:\n  sunshade:\n    settings: { zone: roof }\n");
        file.Reload();

        Assert.Equal(("roof", 1), (settings.Find("sunshade")!.Settings["zone"], changes));
    }

    [Fact]
    public async Task SecretReferences_ListedWithTheirKey()
    {
        Write("plugins:\n  sunshade:\n    connections:\n      api: { authSecret: sunshade_token }\n  other:\n");
        using YamlConfigFile<PluginsFile> file = Load();

        IReadOnlyList<SecretReference> references = await new PluginSecretReferences(new YamlPluginSettings(file)).ListAsync(TestExecutionContext.OwnerA, Ct);

        SecretReference reference = Assert.Single(references);
        Assert.Equal(("sunshade_token", "plugins.yaml: plugins.sunshade.connections.api.authSecret", false), (reference.Name.Value, reference.Location, reference.OwnerScoped));
    }

    private PluginConfiguration Resolve(string yaml)
    {
        Write(yaml);
        using YamlConfigFile<PluginsFile> file = Load();
        return PluginConfiguration.Resolve(Manifest(), new YamlPluginSettings(file).Find("sunshade"));
    }

    private void Write(string yaml) => _config.Write("plugins.yaml", yaml);

    private YamlConfigFile<PluginsFile> Load() => YamlConfigFile.Load<PluginsFile>(
        Path.Combine(_config.Path, "plugins.yaml"), new ConfigSecretScanner(), file => PluginsFile.Validate(file, new Dictionary<string, string> { ["proxmox"] = "the proxmox section of marshal.yaml" }), NullLogger.Instance, watch: false);

    private static PluginManifest Manifest()
    {
        PluginManifestResult result = PluginManifestParser.Parse("""
            apiVersion: 1
            id: sunshade
            name: Sunshade
            version: 1.0.0
            description: Sunshades
            connections:
              api: { auth: { type: header, name: Authorization } }
              secure: { auth: { type: basic } }
              weather: { url: "https://api.example/v1" }
            settings:
              maxWind: { type: number, default: 40, description: Wind }
              zone: { type: string, description: Zone }
              floors: { type: integer, default: 1, description: Floors }
              dark: { type: boolean, default: false, description: Dark }
            """, new PluginOrigin("sunshade", IsBundled: false, new HashSet<string>()));
        return result.Manifest!;
    }
}
