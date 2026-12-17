namespace Marshal.Plugins.Bundles;

/// <summary>Outcome of reading a manifest.</summary>
/// <param name="Manifest">The manifest; null when there are problems.</param>
/// <param name="Problems">Every problem found, in file order per section.</param>
public sealed record PluginManifestResult(PluginManifest? Manifest, IReadOnlyList<PluginProblem> Problems);
