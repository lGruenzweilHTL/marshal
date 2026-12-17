namespace Marshal.Plugins.Bundles;

/// <summary>
/// A place plugins come from.
/// </summary>
public interface IPluginSource
{
    /// <summary>True when the plugins are part of Marshal and need no approval.</summary>
    bool IsBundled { get; }

    /// <summary>Reads every plugin as it is now, including ones with problems.</summary>
    IReadOnlyList<PluginBundle> Read();

    /// <summary>Calls <paramref name="listener"/> after files may have changed, until the result is disposed.</summary>
    IDisposable OnChange(Action listener);
}
