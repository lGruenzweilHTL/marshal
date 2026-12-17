using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Tools;
using Marshal.Core.Configuration;
using Marshal.Plugins.Bundled;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Http;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Marshal.Plugins.Tests.Catalog;
using Marshal.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Marshal.Plugins.Tests.Proxmox;

/// <summary>The bundled Proxmox plugin as the host runs it from the <c>proxmox</c> section.</summary>
internal sealed class ProxmoxHarness : IDisposable
{
    private readonly ServiceProvider _options;
    private readonly JintScriptHost _scripts = new(PluginLimits.Default, TimeProvider.System, NullLogger<JintScriptHost>.Instance);
    private readonly PluginHttpConnector _http;
    private readonly PluginCatalog _catalog;

    public ProxmoxHarness(Dictionary<string, string?> section, FakeSecretStore? secrets = null)
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(section).Build();
        _options = new ServiceCollection().AddProxmoxSettings(configuration).BuildServiceProvider();
        _http = new PluginHttpConnector(PluginLimits.Default, secrets ?? Secrets(FakeProxmox.TokenValue + "\n"), TimeProvider.System, NullLogger<PluginHttpConnector>.Instance);
        var scanner = new ConfigSecretScanner();
        _catalog = new PluginCatalog(
            [new EmbeddedPluginSource(scanner)],
            _options.GetServices<IPluginSettingsSource>(),
            new InMemoryPluginApprovals(),
            _scripts,
            scanner,
            new PluginAnnouncer(new CatalogFixture.Owner(), new FakeNotificationSender(), new CatalogFixture.Profiles("en"), NullLogger<PluginAnnouncer>.Instance),
            TimeProvider.System,
            NullLogger<PluginCatalog>.Instance);
    }

    public static Dictionary<string, string?> Section(Uri url, string? fingerprint) => new()
    {
        ["proxmox:url"] = url.ToString(),
        ["proxmox:tokenId"] = FakeProxmox.TokenId,
        ["proxmox:tokenSecret"] = "proxmox_token",
        ["proxmox:certificateFingerprint"] = fingerprint,
    };

    public static FakeSecretStore Secrets(string? token)
    {
        var secrets = new FakeSecretStore();
        if (token is not null)
            secrets.Values["proxmox_token"] = token;
        return secrets;
    }

    public async Task<PluginEntry> PluginAsync()
    {
        await _catalog.StartAsync(TestContext.Current.CancellationToken);
        return _catalog.Find("proxmox")!;
    }

    public async Task<IReadOnlyList<ITool>> ToolsAsync()
    {
        await _catalog.StartAsync(TestContext.Current.CancellationToken);
        List<ITool> tools = [];
        foreach (IToolSource source in new PluginToolSources(_catalog, _scripts, _http, new CatalogFixture.Profiles("en")).Sources)
            tools.AddRange(await source.GetToolsAsync(TestContext.Current.CancellationToken));
        return tools;
    }

    public async Task<Result<ToolOutput>> CallAsync(string name, object? arguments = null, MarshalExecutionContext? context = null)
    {
        ITool tool = (await ToolsAsync()).Single(tool => tool.Descriptor.Id.ToString() == $"infra.{name}");
        return await tool.InvokeAsync(new ToolInvocation(JsonSerializer.SerializeToElement(arguments ?? new { }), context ?? TestExecutionContext.Text()), TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        _catalog.Dispose();
        _http.Dispose();
        _scripts.Dispose();
        _options.Dispose();
    }
}
