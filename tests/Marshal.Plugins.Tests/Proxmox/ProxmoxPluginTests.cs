using Marshal.Abstractions.Plugins;
using Marshal.Core.Configuration;
using Marshal.Plugins.Bundled;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Settings;

namespace Marshal.Plugins.Tests.Proxmox;

public sealed class ProxmoxPluginTests
{
    private static readonly Uri _url = new("https://pve.lan:8006/");

    [Fact]
    public void EmbeddedSource_ReadsEveryBundledPlugin()
    {
        var source = new EmbeddedPluginSource(new ConfigSecretScanner());

        IReadOnlyList<PluginBundle> bundles = source.Read();

        Assert.True(source.IsBundled);
        Assert.Equal(BundledPlugins.ConfiguredIn.Keys.Order(StringComparer.Ordinal), bundles.Select(bundle => bundle.Folder));
        Assert.All(bundles, bundle => Assert.Equal((true, 0), (bundle.IsBundled, bundle.Problems.Count)));
        Assert.Equal(["plugin.js", "plugin.yaml"], bundles.Single(bundle => bundle.Folder == "proxmox").Files.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Configured_ActiveWithoutApproval()
    {
        using var infra = new ProxmoxHarness(ProxmoxHarness.Section(_url, null));

        PluginEntry plugin = await infra.PluginAsync();

        Assert.Equal((PluginState.Active, (PluginApproval?)null), (plugin.State, plugin.Approval));
        Assert.Empty(plugin.Problems);
    }

    [Fact]
    public async Task WithoutUrl_TurnedOff()
    {
        using var infra = new ProxmoxHarness([]);

        PluginEntry plugin = await infra.PluginAsync();

        Assert.Equal(PluginState.Disabled, plugin.State);
        Assert.Empty(plugin.Problems);
    }

    [Theory]
    [InlineData("https://pve.lan:8006/")]
    [InlineData("https://pve.lan:8006")]
    [InlineData("https://pve.lan:8006//")]
    public async Task Connection_FromTheProxmoxSection(string url)
    {
        using var infra = new ProxmoxHarness(ProxmoxHarness.Section(new Uri(url), FakeProxmox.Fingerprint));

        PluginConnectionConfiguration connection = (await infra.PluginAsync()).Configuration!.Connections["api"];

        Assert.Equal(("https://pve.lan:8006/api2/json/", "proxmox_token", FakeProxmox.Fingerprint), (connection.Url.ToString(), connection.Secret?.Value, connection.CertificateFingerprint));
    }

    [Fact]
    public async Task Connection_BehindAPathKeepsIt()
    {
        using var infra = new ProxmoxHarness(ProxmoxHarness.Section(new Uri("https://proxy.lan/pve/"), null));

        Assert.Equal("https://proxy.lan/pve/api2/json/", (await infra.PluginAsync()).Configuration!.Connections["api"].Url.ToString());
    }
}
