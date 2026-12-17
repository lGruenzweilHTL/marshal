using System.Text;
using Marshal.Abstractions;
using Marshal.Abstractions.Identity;
using Marshal.Core.Configuration;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Marshal.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Plugins.Tests.Catalog;

/// <summary>A catalog over plugins and settings in memory.</summary>
internal sealed class CatalogFixture : IDisposable
{
    public const string Manifest = """
        apiVersion: 1
        id: sunshade
        name: Sunshade
        version: 1.0.0
        description: Sunshades and awnings
        tools:
          status:
            description: Position of every sunshade.
            parameters: { type: object, properties: {} }
            tier: safe
            trustedOutput: true
        """;

    public const string Script = "export function status() { return 'v1'; }";

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));

    public MemoryPluginSource Folder { get; } = new(false);

    public MemoryPluginSource Bundled { get; } = new(true);

    public MemorySettings Settings { get; } = new();

    public InMemoryPluginApprovals Approvals { get; } = new();

    public FakeNotificationSender Notifications { get; } = new();

    public ListLogger<PluginCatalog> Log { get; } = new();

    public JintScriptHost Host { get; } = new(PluginLimits.Default, TimeProvider.System, NullLogger<JintScriptHost>.Instance);

    /// <summary>Used instead of <see cref="Host"/> when set.</summary>
    public IPluginScriptHost? Scripts { get; init; }

    public string Language { get; init; } = "en";

    private PluginCatalog? _catalog;

    public PluginCatalog Catalog => _catalog ??= new PluginCatalog(
        [Bundled, Folder],
        [Settings],
        Approvals,
        Scripts ?? Host,
        new ConfigSecretScanner(),
        new PluginAnnouncer(new Owner(), Notifications, new Profiles(Language), NullLogger<PluginAnnouncer>.Instance),
        Time,
        Log);

    public PluginEntry Sunshade => Catalog.Find("sunshade")!;

    public CatalogFixture WithSunshade(string manifest = Manifest, string script = Script)
    {
        Folder.Plugins["sunshade"] = new() { ["plugin.yaml"] = manifest, ["plugin.js"] = script };
        return this;
    }

    public async Task<CatalogFixture> StartAsync()
    {
        await Catalog.StartAsync(TestContext.Current.CancellationToken);
        return this;
    }

    public async Task ChangeAsync(Action change)
    {
        change();
        Folder.Changed();
        await Catalog.WhenIdleAsync();
    }

    public Task<Result<PluginEntry>> DecideAsync(bool approve = true, string? fingerprint = null) =>
        Catalog.DecideAsync("sunshade", fingerprint ?? Sunshade.Bundle.Fingerprint!, approve, TestExecutionContext.OwnerA, TestContext.Current.CancellationToken);

    public void Dispose()
    {
        _catalog?.Dispose();
        Host.Dispose();
    }

    public sealed class Owner : IInstanceOwner
    {
        public Task<OwnerId> GetAsync(CancellationToken cancellationToken) => Task.FromResult(TestExecutionContext.OwnerA);
    }

    public sealed class Profiles(string language) : IUserProfileProvider
    {
        public Task<Result<UserProfile>> GetAsync(OwnerId owner, CancellationToken cancellationToken) =>
            Task.FromResult<Result<UserProfile>>(new UserProfile(owner, "Test", language, "Europe/Vienna"));
    }
}

internal sealed class MemoryPluginSource(bool isBundled) : IPluginSource
{
    private readonly List<Action> _listeners = [];

    public Dictionary<string, Dictionary<string, string>> Plugins { get; } = [];

    public bool IsBundled => isBundled;

    public IReadOnlyList<PluginBundle> Read() =>
    [
        .. Plugins.Select(plugin => PluginBundleReader.Create(
            plugin.Key, isBundled, plugin.Value.ToDictionary(file => file.Key, file => Encoding.UTF8.GetBytes(file.Value)), [], new ConfigSecretScanner())),
    ];

    public IDisposable OnChange(Action listener)
    {
        _listeners.Add(listener);
        return new CancellationTokenSource();
    }

    public void Changed() => _listeners.ForEach(listener => listener());
}

internal sealed class MemorySettings : IPluginSettingsSource
{
    private readonly List<Action> _listeners = [];

    public Dictionary<string, PluginUserValues> Values { get; } = [];

    public IReadOnlyList<string> PluginIds => [.. Values.Keys];

    public PluginUserValues? Find(string pluginId) => Values.GetValueOrDefault(pluginId);

    public IDisposable OnChange(Action listener)
    {
        _listeners.Add(listener);
        return new CancellationTokenSource();
    }

    public void Set(string id, bool enabled = true, Dictionary<string, PluginConnectionEntry>? connections = null, Dictionary<string, string?>? settings = null)
    {
        Values[id] = new PluginUserValues("plugins.yaml", $"plugins.{id}", enabled, connections ?? [], settings ?? []);
        _listeners.ForEach(listener => listener());
    }
}
