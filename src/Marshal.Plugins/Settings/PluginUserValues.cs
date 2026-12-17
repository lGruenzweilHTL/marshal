namespace Marshal.Plugins.Settings;

/// <summary>
/// What the user set for one plugin, before it is checked against the manifest.
/// </summary>
/// <param name="File">File the values are from.</param>
/// <param name="KeyPrefix">Key path of the values in that file, without a trailing dot.</param>
/// <param name="Enabled">False when the user turned the plugin off.</param>
/// <param name="Connections">Values by connection name.</param>
/// <param name="Settings">Text by setting key.</param>
public sealed record PluginUserValues(
    string File,
    string KeyPrefix,
    bool Enabled,
    IReadOnlyDictionary<string, PluginConnectionEntry> Connections,
    IReadOnlyDictionary<string, string?> Settings);
