namespace Marshal.Plugins.Bundles;

/// <summary>
/// The files of one plugin, read once. Everything later (checks, review, execution) uses exactly these contents.
/// </summary>
/// <param name="Folder">Name of the plugin's folder.</param>
/// <param name="IsBundled">True for a plugin shipped inside Marshal.</param>
/// <param name="Fingerprint">SHA-256 over all paths and bytes; null when not every file could be read.</param>
/// <param name="Files">Text by path relative to the folder, with <c>/</c> as separator.</param>
/// <param name="Problems">Files that are not allowed, and literal credentials.</param>
public sealed record PluginBundle(string Folder, bool IsBundled, string? Fingerprint, IReadOnlyDictionary<string, string> Files, IReadOnlyList<PluginProblem> Problems);
