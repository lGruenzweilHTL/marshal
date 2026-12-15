using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Tests.Configuration.Editing;

/// <summary>In-memory file store; the version check and the <c>beforeReplace</c> hook behave like the real one.</summary>
internal sealed class FakeConfigFileStore : IConfigFileStore
{
    public Dictionary<string, string> Files { get; } = [];

    public bool Writable { get; set; } = true;

    public List<string> Log { get; } = [];

    public Result<string> Resolve(string relativePath) =>
        ConfigPaths.Segments(relativePath) is null ? ConfigFileErrors.Invalid(relativePath) : relativePath;

    public Task<Result<ConfigFileContent>> ReadAsync(string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult<Result<ConfigFileContent>>(Current(relativePath));

    public Task<IReadOnlyList<ConfigFileEntry>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ConfigFileEntry>>([]);

    public async Task<Result<string>> WriteAsync(string relativePath, string text, string expectedVersion, Func<ConfigFileContent, CancellationToken, Task<Result>>? beforeReplace = null, CancellationToken cancellationToken = default)
    {
        ConfigFileContent current = Current(relativePath);
        if (current.Version != expectedVersion)
            return ConfigFileErrors.Stale(relativePath);
        if (beforeReplace is not null && await beforeReplace(current, cancellationToken) is { IsFailure: true } failed)
            return failed.Error;

        Files[relativePath] = text;
        Log.Add($"write {relativePath}");
        return ConfigFileVersion.Of(System.Text.Encoding.UTF8.GetBytes(text));
    }

    public async Task<Result> DeleteAsync(string relativePath, string expectedVersion, Func<ConfigFileContent, CancellationToken, Task<Result>>? beforeDelete = null, bool deleteFolder = false, CancellationToken cancellationToken = default)
    {
        ConfigFileContent current = Current(relativePath);
        if (!current.Exists)
            return ConfigFileErrors.Missing(relativePath);
        if (current.Version != expectedVersion)
            return ConfigFileErrors.Stale(relativePath);
        if (beforeDelete is not null && await beforeDelete(current, cancellationToken) is { IsFailure: true } failed)
            return failed.Error;

        Files.Remove(relativePath);
        Log.Add($"delete {relativePath}{(deleteFolder ? " (folder)" : "")}");
        return Result.Success();
    }

    public bool IsWritable() => Writable;

    public string VersionOf(string path) => Current(path).Version;

    private ConfigFileContent Current(string path) =>
        Files.TryGetValue(path, out string? text)
            ? new ConfigFileContent(path, text, ConfigFileVersion.Of(System.Text.Encoding.UTF8.GetBytes(text)))
            : new ConfigFileContent(path, null, ConfigFileVersion.Absent);
}

/// <summary>History that copies from the fake store and keeps the copies in a list per path.</summary>
internal sealed class FakeConfigHistory(FakeConfigFileStore store) : IConfigHistory
{
    private readonly Dictionary<string, List<(ConfigHistoryEntry Entry, Dictionary<string, string> Files)>> _copies = [];
    private int _next;

    public List<string> Copied { get; } = [];

    public Task<Result<ConfigHistoryEntry?>> CopyAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        bool folder = !relativePath.Contains('.', StringComparison.Ordinal);
        Dictionary<string, string> files = folder
            ? store.Files.Where(file => file.Key.StartsWith(relativePath + "/", StringComparison.Ordinal)).ToDictionary(file => file.Key[(relativePath.Length + 1)..], file => file.Value)
            : store.Files.Where(file => file.Key == relativePath).ToDictionary(file => Path.GetFileName(file.Key), file => file.Value);
        if (files.Count == 0)
            return Task.FromResult<Result<ConfigHistoryEntry?>>((ConfigHistoryEntry?)null);

        var entry = new ConfigHistoryEntry($"h{++_next}", DateTimeOffset.UnixEpoch.AddMinutes(_next), folder);
        if (!_copies.TryGetValue(relativePath, out List<(ConfigHistoryEntry, Dictionary<string, string>)>? list))
            _copies[relativePath] = list = [];
        list.Insert(0, (entry, files));
        Copied.Add(relativePath);
        return Task.FromResult<Result<ConfigHistoryEntry?>>(entry);
    }

    public Task<Result<IReadOnlyList<ConfigHistoryEntry>>> ListAsync(string relativePath, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ConfigHistoryEntry> entries = _copies.TryGetValue(relativePath, out List<(ConfigHistoryEntry Entry, Dictionary<string, string> Files)>? list)
            ? [.. list.Select(copy => copy.Entry)]
            : [];
        return Task.FromResult(Result.Success(entries));
    }

    public Task<Result<ConfigHistorySnapshot>> ReadAsync(string relativePath, string id, CancellationToken cancellationToken = default)
    {
        if (_copies.TryGetValue(relativePath, out List<(ConfigHistoryEntry Entry, Dictionary<string, string> Files)>? list)
            && list.FirstOrDefault(copy => copy.Entry.Id == id) is { Entry: not null } found)
        {
            return Task.FromResult<Result<ConfigHistorySnapshot>>(new ConfigHistorySnapshot(found.Entry, found.Files));
        }

        return Task.FromResult<Result<ConfigHistorySnapshot>>(ConfigFileErrors.Missing(id));
    }
}

/// <summary>A kind that accepts <c>*.yaml</c> files and rejects text containing <c>BAD</c>.</summary>
internal sealed class FakeConfigFileKind(string name = "fake", bool requiresRestart = false) : IConfigFileKind
{
    public Result ReloadResult { get; set; } = Result.Success();

    public List<string> Reloaded { get; } = [];

    public string Name => name;

    public bool RequiresRestart => requiresRestart;

    public bool Matches(string relativePath) => relativePath.EndsWith(".yaml", StringComparison.Ordinal) || relativePath.StartsWith("skills/", StringComparison.Ordinal);

    public ConfigValidationError? ValidateName(string relativePath) =>
        Path.GetFileNameWithoutExtension(relativePath).Any(char.IsUpper) ? new ConfigValidationError(null, null, null, "The name must be lowercase.") : null;

    public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text) =>
        text.Contains("BAD", StringComparison.Ordinal)
            ? [new ConfigValidationError("a.b", 2, 1, "is bad."), new ConfigValidationError(null, 3, null, "is also bad.")]
            : [];

    public Result Reload(string relativePath)
    {
        Reloaded.Add(relativePath);
        return ReloadResult;
    }
}

internal sealed class FakeDemoMode : IConfigDemoMode
{
    public bool IsDemo { get; set; }
}
