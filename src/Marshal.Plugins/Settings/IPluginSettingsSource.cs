namespace Marshal.Plugins.Settings;

/// <summary>
/// A place the user's values for plugins come from.
/// </summary>
public interface IPluginSettingsSource
{
    /// <summary>Ids of the plugins this source has values for.</summary>
    IReadOnlyList<string> PluginIds { get; }

    /// <summary>The values for a plugin; null when this source has none.</summary>
    PluginUserValues? Find(string pluginId);

    /// <summary>Calls <paramref name="listener"/> after the values changed, until the result is disposed.</summary>
    IDisposable OnChange(Action listener);
}
