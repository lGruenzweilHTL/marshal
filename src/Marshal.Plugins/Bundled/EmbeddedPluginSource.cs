using System.Reflection;
using Marshal.Core.Configuration;
using Marshal.Plugins.Bundles;

namespace Marshal.Plugins.Bundled;

/// <summary>
/// Plugins embedded in this assembly (<c>Bundled/&lt;id&gt;/</c> in the source). They cannot change while Marshal runs.
/// </summary>
public sealed class EmbeddedPluginSource(IConfigSecretScanner scanner) : IPluginSource
{
    private const string Prefix = "bundled/";

    private readonly Lazy<IReadOnlyList<PluginBundle>> _bundles = new(() => Load(scanner));

    /// <inheritdoc />
    public bool IsBundled => true;

    /// <inheritdoc />
    public IReadOnlyList<PluginBundle> Read() => _bundles.Value;

    /// <inheritdoc />
    public IDisposable OnChange(Action listener) => NoSubscription.Instance;

    private static PluginBundle[] Load(IConfigSecretScanner scanner)
    {
        Assembly assembly = typeof(EmbeddedPluginSource).Assembly;
        return
        [
            .. assembly.GetManifestResourceNames()
                .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
                .Select(name => (Resource: name, Path: name[Prefix.Length..].Replace('\\', '/')))
                .GroupBy(file => file.Path[..file.Path.IndexOf('/', StringComparison.Ordinal)], StringComparer.Ordinal)
                .OrderBy(plugin => plugin.Key, StringComparer.Ordinal)
                .Select(plugin => PluginBundleReader.Create(
                    plugin.Key, isBundled: true, plugin.ToDictionary(file => file.Path[(plugin.Key.Length + 1)..], file => ReadResource(assembly, file.Resource), StringComparer.Ordinal), [], scanner)),
        ];
    }

    private static byte[] ReadResource(Assembly assembly, string name)
    {
        using Stream stream = assembly.GetManifestResourceStream(name)!;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
