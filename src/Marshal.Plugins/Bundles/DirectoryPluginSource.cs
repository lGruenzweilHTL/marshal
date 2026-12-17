using Marshal.Core.Configuration;
using Microsoft.Extensions.Primitives;

namespace Marshal.Plugins.Bundles;

/// <summary>
/// Plugins in <c>/config/plugins/&lt;id&gt;/</c>. Hidden folders are no plugins.
/// </summary>
public sealed class DirectoryPluginSource(string directory, IConfigSecretScanner scanner, IConfigWatcher? watcher = null, TimeProvider? time = null) : IPluginSource
{
    /// <summary>Folder below the config directory.</summary>
    public const string DirectoryName = "plugins";

    private const string Filter = DirectoryName + "/**/*";

    /// <summary>How often the folder is compared, because file events get lost when whole folders are copied in.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(5);

    /// <inheritdoc />
    public bool IsBundled => false;

    /// <inheritdoc />
    public IReadOnlyList<PluginBundle> Read()
    {
        if (!Directory.Exists(directory))
            return [];

        return
        [
            .. Directory.EnumerateDirectories(directory)
                .Where(path => Path.GetFileName(path)[0] != '.')
                .Order(StringComparer.Ordinal)
                .Select(path => PluginBundleReader.ReadDirectory(path, isBundled: false, scanner)),
        ];
    }

    /// <inheritdoc />
    public IDisposable OnChange(Action listener) =>
        watcher is null ? NoSubscription.Instance : new Subscription(
            ChangeToken.OnChange(() => watcher.Watch(Filter), listener),
            new FolderCheck(directory, CheckInterval, time ?? TimeProvider.System, listener));

    private sealed class Subscription(IDisposable events, IDisposable check) : IDisposable
    {
        public void Dispose()
        {
            events.Dispose();
            check.Dispose();
        }
    }
}
