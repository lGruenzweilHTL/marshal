using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// Copies of config content kept before a write or delete. A history is kept per path: a file path (<c>risk.yaml</c>) holds
/// copies of that file, a folder path (<c>skills/rss</c>) holds copies of the whole folder. Copies are newest first and pruned
/// to <see cref="ConfigEditingOptions.HistoryLimit"/> per path.
/// </summary>
public interface IConfigHistory
{
    /// <summary>Copies the file or folder as it is now. A success with <c>null</c> when it does not exist (nothing to keep).</summary>
    Task<Result<ConfigHistoryEntry?>> CopyAsync(string relativePath, CancellationToken cancellationToken = default);

    /// <summary>The copies of a path, newest first.</summary>
    Task<Result<IReadOnlyList<ConfigHistoryEntry>>> ListAsync(string relativePath, CancellationToken cancellationToken = default);

    /// <summary>The content of one copy, or <see cref="ErrorType.NotFound"/>.</summary>
    Task<Result<ConfigHistorySnapshot>> ReadAsync(string relativePath, string id, CancellationToken cancellationToken = default);
}

/// <summary>One history copy.</summary>
/// <param name="Id">Opaque id; sorts oldest first.</param>
/// <param name="CreatedAt">When the copy was made.</param>
/// <param name="IsFolder">True for a copy of a folder.</param>
public sealed record ConfigHistoryEntry(string Id, DateTimeOffset CreatedAt, bool IsFolder);

/// <summary>The files of one history copy.</summary>
/// <param name="Entry">The copy.</param>
/// <param name="Files">Text by path: the file name for a file copy, paths relative to the folder (<c>/</c> separators) for a folder copy.</param>
public sealed record ConfigHistorySnapshot(ConfigHistoryEntry Entry, IReadOnlyDictionary<string, string> Files);
