using Marshal.Core.Configuration;

namespace Marshal.Plugins.Settings;

/// <summary>
/// The values in <c>/config/plugins.yaml</c>, hot-reloaded; a broken reload keeps the previous values.
/// </summary>
public sealed class YamlPluginSettings(YamlConfigFile<PluginsFile> file) : IPluginSettingsSource
{
    /// <inheritdoc />
    public IReadOnlyList<string> PluginIds => [.. (file.CurrentValue.Plugins ?? []).Keys.Order(StringComparer.Ordinal)];

    /// <inheritdoc />
    public PluginUserValues? Find(string pluginId) => file.CurrentValue.ValuesOf(pluginId);

    /// <inheritdoc />
    public IDisposable OnChange(Action listener) => file.OnChange((_, _) => listener())!;
}
