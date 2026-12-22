using System.Collections.Concurrent;
using System.Text;
using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// <see cref="IConfigFileStore"/> over a directory. A write goes to <c>.&lt;name&gt;.&lt;guid&gt;.tmp</c> in the same directory
/// and replaces the file by rename, keeping its file mode (its group comes from a setgid folder), so readers and the watcher see the old or the new content and the
/// temporary name never matches a watched pattern. Outside editors are covered by the version check alone.
/// </summary>
public sealed class FileConfigFileStore : IConfigFileStore
{
    private const UnixFileMode GroupWritableFile = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead;

    private static readonly UTF8Encoding _utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private readonly string _root;
    private readonly IConfigFileKind[] _kinds;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

    public FileConfigFileStore(string directory, IEnumerable<IConfigFileKind> kinds)
    {
        _root = Path.GetFullPath(directory);
        _kinds = [.. kinds];
    }

    /// <inheritdoc />
    public Result<string> Resolve(string relativePath)
    {
        if (ConfigPaths.Segments(relativePath) is not { } segments)
            return ConfigFileErrors.Invalid(relativePath);

        // Every existing component is followed through symbolic links and must stay inside the directory.
        string current = _root;
        foreach (string segment in segments)
        {
            current = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.LinkTarget is null)
                continue;

            string target = FinalPath(current);
            if (!IsInside(target))
                return ConfigFileErrors.Invalid(relativePath);

            current = target;
        }

        return Path.Combine(_root, Path.Combine(segments));
    }

    /// <inheritdoc />
    public async Task<Result<ConfigFileContent>> ReadAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        Result<string> resolved = Resolve(relativePath);
        if (resolved.IsFailure)
            return resolved.Error;

        return await ReadFileAsync(relativePath, resolved.Value, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConfigFileEntry>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_root))
            return [];

        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 8, IgnoreInaccessible = true };
        var entries = new List<ConfigFileEntry>();
        foreach (string file in Directory.EnumerateFiles(_root, "*", options))
        {
            string relative = Path.GetRelativePath(_root, file).Replace(Path.DirectorySeparatorChar, '/');
            if (_kinds.FirstOrDefault(kind => kind.Matches(relative)) is not { } kind || Resolve(relative).IsFailure)
                continue;

            Result<ConfigFileContent> content = await ReadFileAsync(relative, file, cancellationToken);
            if (content.IsSuccess && content.Value.Exists)
                entries.Add(new ConfigFileEntry(relative, kind.Name, content.Value.Version));
        }

        entries.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
        return entries;
    }

    /// <inheritdoc />
    public async Task<Result<string>> WriteAsync(
        string relativePath,
        string text,
        string expectedVersion,
        Func<ConfigFileContent, CancellationToken, Task<Result>>? beforeReplace = null,
        CancellationToken cancellationToken = default)
    {
        Result<string> resolved = Resolve(relativePath);
        if (resolved.IsFailure)
            return resolved.Error;

        string path = resolved.Value;
        SemaphoreSlim gate = _locks.GetOrAdd(relativePath, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            Result<ConfigFileContent> current = await ReadFileAsync(relativePath, path, cancellationToken);
            if (current.IsFailure)
                return current.Error;
            if (current.Value.Version != expectedVersion)
                return ConfigFileErrors.Stale(relativePath);

            if (beforeReplace is not null && await beforeReplace(current.Value, cancellationToken) is { IsFailure: true } refused)
                return refused.Error;

            byte[] bytes = _utf8.GetBytes(text);
            ReplaceAtomically(path, bytes);
            return ConfigFileVersion.Of(bytes);
        }
        catch (UnauthorizedAccessException exception)
        {
            return IsWritable() ? ConfigFileErrors.Failed(relativePath, exception) : ConfigFileErrors.NotWritable();
        }
        catch (IOException exception)
        {
            // A full disk fails the probe as well; report the real cause, not "not writable".
            return ConfigFileErrors.Failed(relativePath, exception);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result> DeleteAsync(
        string relativePath,
        string expectedVersion,
        Func<ConfigFileContent, CancellationToken, Task<Result>>? beforeDelete = null,
        bool deleteFolder = false,
        CancellationToken cancellationToken = default)
    {
        Result<string> resolved = Resolve(relativePath);
        if (resolved.IsFailure)
            return resolved.Error;

        string path = resolved.Value;
        SemaphoreSlim gate = _locks.GetOrAdd(relativePath, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            Result<ConfigFileContent> current = await ReadFileAsync(relativePath, path, cancellationToken);
            if (current.IsFailure)
                return current.Error;
            if (!current.Value.Exists)
                return ConfigFileErrors.Missing(relativePath);
            if (current.Value.Version != expectedVersion)
                return ConfigFileErrors.Stale(relativePath);

            if (beforeDelete is not null && await beforeDelete(current.Value, cancellationToken) is { IsFailure: true } refused)
                return refused.Error;

            string? folder = Path.GetDirectoryName(path);
            if (deleteFolder && folder is not null && !SamePath(folder, _root))
                Directory.Delete(folder, recursive: true);
            else
                File.Delete(path);

            return Result.Success();
        }
        catch (UnauthorizedAccessException exception)
        {
            return IsWritable() ? ConfigFileErrors.Failed(relativePath, exception) : ConfigFileErrors.NotWritable();
        }
        catch (IOException exception)
        {
            // A full disk fails the probe as well; report the real cause, not "not writable".
            return ConfigFileErrors.Failed(relativePath, exception);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc />
    public bool IsWritable()
    {
        if (!Directory.Exists(_root))
            return false;

        string probe = Path.Combine(_root, TempName("probe"));
        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write))
            {
            }

            File.Delete(probe);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task<Result<ConfigFileContent>> ReadFileAsync(string relativePath, string path, CancellationToken cancellationToken)
    {
        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            return new ConfigFileContent(relativePath, _utf8.GetString(bytes), ConfigFileVersion.Of(bytes));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new ConfigFileContent(relativePath, null, ConfigFileVersion.Absent);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new Error(ConfigFileErrors.Io, $"'{relativePath}' could not be read: {ConfigFileErrors.Cause(exception)}.", ErrorType.Failure);
        }
    }

    private static void ReplaceAtomically(string path, byte[] bytes)
    {
        string directory = Path.GetDirectoryName(path)!;
        CreateFolders(directory);
        string temp = Path.Combine(directory, TempName(Path.GetFileName(path)));
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            // The file keeps its mode. A new file in a folder that Marshal's group may write is group-writable too: the
            // umask of the process would otherwise lock out the host user's group.
            if (!OperatingSystem.IsWindows())
            {
                if (File.Exists(path))
                    File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
                else if (File.GetUnixFileMode(directory).HasFlag(UnixFileMode.GroupWrite))
                    File.SetUnixFileMode(temp, GroupWritableFile);
            }

            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // The original failure is the one to report; a stray hidden temp file is harmless.
            }

            throw;
        }
    }

    // A new folder gets the mode of its parent. The group comes from the parent by itself when that has setgid (the install
    // sets it), so a file Marshal writes keeps the group of the host user's config folder.
    private static void CreateFolders(string directory)
    {
        if (Directory.Exists(directory))
            return;

        string? parent = Path.GetDirectoryName(directory);
        if (parent is not null)
            CreateFolders(parent);

        Directory.CreateDirectory(directory);
        if (!OperatingSystem.IsWindows() && parent is not null)
            File.SetUnixFileMode(directory, File.GetUnixFileMode(parent));
    }

    // Hidden, so neither the watcher globs (*.yaml, *.md) nor the file lists see it.
    private static string TempName(string name) => $".{name}.{Guid.NewGuid():N}.tmp";

    private static string FinalPath(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget is null ? Path.GetFullPath(path) : Path.GetFullPath(info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path);
    }

    private bool IsInside(string path) =>
        path.StartsWith(FinalPath(_root) + Path.DirectorySeparatorChar, StringComparison.Ordinal) || path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static bool SamePath(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.Ordinal);
}
