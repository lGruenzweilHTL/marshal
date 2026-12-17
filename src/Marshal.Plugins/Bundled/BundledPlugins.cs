namespace Marshal.Plugins.Bundled;

/// <summary>The plugins that are part of Marshal.</summary>
public static class BundledPlugins
{
    /// <summary>
    /// Where each bundled plugin is configured, by id. Their settings have a section of their own, so <c>plugins.yaml</c>
    /// refuses these ids.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ConfiguredIn { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [ProxmoxPluginSettings.PluginId] = "the proxmox section of marshal.yaml",
    };
}
