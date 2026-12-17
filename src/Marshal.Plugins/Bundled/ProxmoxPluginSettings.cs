using Marshal.Plugins.Bundles;
using Marshal.Plugins.Settings;
using Microsoft.Extensions.Options;

namespace Marshal.Plugins.Bundled;

/// <summary>
/// The <c>proxmox</c> section of <c>marshal.yaml</c> as settings of the bundled plugin, which is off while
/// <c>proxmox.url</c> is unset. The section is read at startup.
/// </summary>
public sealed class ProxmoxPluginSettings(IOptions<ProxmoxOptions> options) : IPluginSettingsSource
{
    /// <summary>Id of the bundled plugin.</summary>
    public const string PluginId = "proxmox";

    /// <inheritdoc />
    public IReadOnlyList<string> PluginIds => [PluginId];

    /// <inheritdoc />
    public PluginUserValues? Find(string pluginId)
    {
        if (pluginId != PluginId)
            return null;

        ProxmoxOptions section = options.Value;
        var connection = new PluginConnectionEntry
        {
            Url = section.Url is { } url ? $"{url.AbsoluteUri.TrimEnd('/')}/api2/json/" : null,
            AuthSecret = section.TokenSecret,
            CertificateFingerprint = section.CertificateFingerprint,
        };
        return new PluginUserValues(
            "marshal.yaml",
            PluginId,
            section.IsConfigured,
            new Dictionary<string, PluginConnectionEntry> { ["api"] = connection },
            new Dictionary<string, string?> { ["tokenId"] = section.TokenId });
    }

    /// <inheritdoc />
    public IDisposable OnChange(Action listener) => NoSubscription.Instance;
}
