namespace Marshal.Plugins.Bundles;

/// <summary>
/// Where a plugin comes from, which decides the ids and namespaces it may use.
/// </summary>
/// <param name="Folder">Name of the plugin's folder; the manifest id must equal it.</param>
/// <param name="IsBundled">True for a plugin shipped inside Marshal.</param>
/// <param name="BundledIds">Ids of all bundled plugins; no other plugin may use them.</param>
public sealed record PluginOrigin(string Folder, bool IsBundled, IReadOnlySet<string> BundledIds);
