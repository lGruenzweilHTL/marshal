using System.Text;
using System.Text.RegularExpressions;
using Marshal.Abstractions;
using Microsoft.Extensions.Options;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// <see cref="IConfigHistory"/> under <c>/data/config-history</c>: <c>&lt;escaped path&gt;/&lt;id&gt;/file</c> for a file copy and
/// <c>&lt;escaped path&gt;/&lt;id&gt;/folder/...</c> for a folder copy. The id is the copy time in UTC ticks plus a counter, so it
/// sorts by age.
/// </summary>
public sealed partial class FileConfigHistory(IConfigFileStore store, string directory, IOptions<ConfigEditingOptions> options, TimeProvider time) : IConfigHistory
{
    private const string FileName = "file";
    private const string FolderName = "folder";
    private static readonly UTF8Encoding _utf8 = new(false);
    private readonly Lock _gate = new();
    private long _lastTicks;
    private int _counter;

    /// <inheritdoc />
    public Task<Result<ConfigHistoryEntry?>> CopyAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        if (Prepare(relativePath) is not { } prepared)
            return Task.FromResult<Result<ConfigHistoryEntry?>>(ConfigFileErrors.Invalid(relativePath));

        try
        {
            lock (_gate)
            {
                bool isFolder = Directory.Exists(prepared.Source);
                if (!isFolder && !File.Exists(prepared.Source))
                    return Task.FromResult<Result<ConfigHistoryEntry?>>(Result.Success<ConfigHistoryEntry?>(null));

                (string id, DateTimeOffset createdAt) = NextId();
                string target = Path.Combine(prepared.Directory, id);
                Directory.CreateDirectory(target);
                if (isFolder)
                    CopyFolder(prepared.Source, Path.Combine(target, FolderName));
                else
                    File.Copy(prepared.Source, Path.Combine(target, FileName));

                Prune(prepared.Directory);
                return Task.FromResult(Result.Success<ConfigHistoryEntry?>(new ConfigHistoryEntry(id, createdAt, isFolder)));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult<Result<ConfigHistoryEntry?>>(new Error(ConfigFileErrors.Io, $"The history copy of '{relativePath}' failed: {ConfigFileErrors.Cause(exception)}.", ErrorType.Failure));
        }
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<ConfigHistoryEntry>>> ListAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        if (Prepare(relativePath) is not { } prepared)
            return Task.FromResult<Result<IReadOnlyList<ConfigHistoryEntry>>>(ConfigFileErrors.Invalid(relativePath));

        lock (_gate)
            return Task.FromResult(Result.Success<IReadOnlyList<ConfigHistoryEntry>>(Entries(prepared.Directory)));
    }

    /// <inheritdoc />
    public async Task<Result<ConfigHistorySnapshot>> ReadAsync(string relativePath, string id, CancellationToken cancellationToken = default)
    {
        if (Prepare(relativePath) is not { } prepared)
            return ConfigFileErrors.Invalid(relativePath);

        if (!IdPattern().IsMatch(id) || FromId(id) is not { } createdAt || !Directory.Exists(Path.Combine(prepared.Directory, id)))
            return ConfigFileErrors.Missing($"history copy {id}");

        string root = Path.Combine(prepared.Directory, id);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        bool isFolder = Directory.Exists(Path.Combine(root, FolderName));
        try
        {
            if (isFolder)
            {
                string folder = Path.Combine(root, FolderName);
                foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                    files[Path.GetRelativePath(folder, file).Replace(Path.DirectorySeparatorChar, '/')] = _utf8.GetString(await File.ReadAllBytesAsync(file, cancellationToken));
            }
            else
            {
                files[Path.GetFileName(relativePath)] = _utf8.GetString(await File.ReadAllBytesAsync(Path.Combine(root, FileName), cancellationToken));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Error(ConfigFileErrors.Io, $"The history copy {id} could not be read: {ConfigFileErrors.Cause(exception)}.", ErrorType.Failure);
        }

        return new ConfigHistorySnapshot(new ConfigHistoryEntry(id, createdAt, isFolder), files);
    }

    private (string Source, string Directory)? Prepare(string relativePath)
    {
        Result<string> source = store.Resolve(relativePath);
        if (source.IsFailure)
            return null;

        // One flat folder per path: "skills/rss" and "skills/rss/SKILL.md" are different histories.
        return (source.Value, Path.Combine(directory, Uri.EscapeDataString(relativePath)));
    }

    private (string Id, DateTimeOffset CreatedAt) NextId()
    {
        long ticks = time.GetUtcNow().UtcTicks;
        if (ticks <= _lastTicks)
        {
            ticks = _lastTicks;
            _counter++;
        }
        else
        {
            _lastTicks = ticks;
            _counter = 0;
        }

        return ($"{ticks:D19}-{_counter:D4}", new DateTimeOffset(ticks, TimeSpan.Zero));
    }

    private static DateTimeOffset? FromId(string id) =>
        long.TryParse(id.AsSpan(0, 19), out long ticks) && ticks >= 0 && ticks <= DateTime.MaxValue.Ticks ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;

    private static List<ConfigHistoryEntry> Entries(string path)
    {
        if (!Directory.Exists(path))
            return [];

        return [.. Directory.EnumerateDirectories(path)
            .Select(Path.GetFileName)
            .Where(name => name is not null && IdPattern().IsMatch(name))
            .Order(StringComparer.Ordinal)
            .Reverse()
            .Select(name => new ConfigHistoryEntry(name!, FromId(name!) ?? default, Directory.Exists(Path.Combine(path, name!, FolderName))))];
    }

    private void Prune(string path)
    {
        foreach (ConfigHistoryEntry stale in Entries(path).Skip(options.Value.HistoryLimit))
            Directory.Delete(Path.Combine(path, stale.Id), recursive: true);
    }

    // Symbolic links are skipped, so a link inside a skill folder cannot pull in a file from elsewhere.
    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        var enumeration = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System, MaxRecursionDepth = 8 };
        foreach (string file in Directory.EnumerateFiles(source, "*", enumeration))
        {
            string destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }

    [GeneratedRegex(@"^\d{19}-\d{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
