using System.IO.Enumeration;

namespace Marshal.Plugins.Bundles;

/// <summary>
/// Compares names, sizes and times of the files in a folder at a fixed interval and reports a difference. Reads no file
/// and follows no link.
/// </summary>
internal sealed class FolderCheck : IDisposable
{
    // A folder far over the limits of a plugin is not walked to the end.
    private const int MaxEntries = 4096;

    private readonly string _directory;
    private readonly Action _listener;
    private readonly Lock _lock = new();
    private readonly ITimer _timer;
    private string[] _known;

    public FolderCheck(string directory, TimeSpan interval, TimeProvider time, Action listener)
    {
        _directory = directory;
        _listener = listener;
        _known = Entries();
        _timer = time.CreateTimer(_ => Check(), null, interval, interval);
    }

    /// <inheritdoc />
    public void Dispose() => _timer.Dispose();

    private void Check()
    {
        lock (_lock)
        {
            string[] current = Entries();
            if (current.AsSpan().SequenceEqual(_known))
                return;

            _known = current;
        }

        _listener();
    }

    private string[] Entries()
    {
        try
        {
            var entries = new FileSystemEnumerable<string>(_directory, (ref FileSystemEntry entry) => Describe(ref entry), new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 })
            {
                ShouldRecursePredicate = (ref FileSystemEntry entry) => !entry.Attributes.HasFlag(FileAttributes.ReparsePoint),
            };
            return [.. entries.Take(MaxEntries).Order(StringComparer.Ordinal)];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return []; // Not there, or gone while looking.
        }
    }

    // The time of a link is that of its target, which is none of our business.
    private static string Describe(ref FileSystemEntry entry) =>
        entry.IsDirectory || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)
            ? entry.ToFullPath()
            : $"{entry.ToFullPath()}\0{entry.Length}\0{entry.LastWriteTimeUtc.UtcTicks}";
}
