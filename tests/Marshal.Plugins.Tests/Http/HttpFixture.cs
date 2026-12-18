using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Secrets;
using Marshal.Abstractions.Tools;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Http;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Marshal.Testing;

namespace Marshal.Plugins.Tests.Http;

/// <summary>Opens the real HTTP client of a call with one connection named <c>api</c>.</summary>
internal sealed class HttpFixture(Uri url) : IDisposable
{
    public PluginLimits Limits { get; init; } = PluginLimits.Default with { RetryDelay = TimeSpan.FromMilliseconds(5) };

    public PluginAuth Auth { get; init; } = PluginAuth.None;

    public string? Username { get; init; }

    public string? Fingerprint { get; init; }

    public string[] Methods { get; init; } = ["GET"];

    public Dictionary<string, JsonElement> Settings { get; init; } = [];

    public ISecretStore? SecretStore { get; init; }

    public FakeSecretStore Secrets { get; } = new() { Values = { ["shade_token"] = "geheim-123" } };

    public ListLogger<PluginHttpConnector> Log { get; } = new();

    private PluginHttpConnector? _connector;

    public IPluginHttp Open()
    {
        _connector ??= new PluginHttpConnector(Limits, SecretStore ?? Secrets, TimeProvider.System, Log);
        var connection = new PluginConnectionConfiguration("api", url, Auth, Auth.Type == PluginAuthType.None ? null : SecretName.Create("shade_token").Value, Username, Fingerprint);
        var tool = new PluginToolManifest("run", "Runs.", JsonSerializer.SerializeToElement(new { type = "object" }), RiskTier.Safe, true, Methods, false, new Dictionary<string, string>());
        var configuration = new PluginConfiguration(true, new Dictionary<string, PluginConnectionConfiguration> { ["api"] = connection }, Settings, [], []);
        return _connector.Open("sunshade", "shades", tool, configuration);
    }

    public Task<Result<PluginHttpResponse>> GetAsync(string path, params (string Key, string Value)[] query) =>
        SendAsync(new PluginHttpRequest("api", "GET", path, [.. query.Select(pair => KeyValuePair.Create(pair.Key, pair.Value))]));

    public Task<Result<PluginHttpResponse>> SendAsync(PluginHttpRequest request) => Open().SendAsync(request, TestContext.Current.CancellationToken);

    public void Dispose() => _connector?.Dispose();
}
