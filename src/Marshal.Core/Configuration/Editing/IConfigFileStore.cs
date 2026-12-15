using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// Files of the config directory: path guarding, reads with a version, atomic writes that expect a version, deletes and the
/// writability probe. Paths are relative to the config directory with <c>/</c> separators; an unsafe path fails with
/// <see cref="ConfigFileErrors.InvalidPath"/>. Which paths are editable is up to <see cref="IConfigFileKind"/>.
/// </summary>
public interface IConfigFileStore
{
    /// <summary>The absolute path of <paramref name="relativePath"/>, or a failure when it is unsafe or leaves the directory (also through symbolic links).</summary>
    Result<string> Resolve(string relativePath);

    /// <summary>Reads a file; one that does not exist is a success with <see cref="ConfigFileVersion.Absent"/>.</summary>
    Task<Result<ConfigFileContent>> ReadAsync(string relativePath, CancellationToken cancellationToken = default);

    /// <summary>The files a kind accepts, sorted by path, with their versions.</summary>
    Task<IReadOnlyList<ConfigFileEntry>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces (or creates, with <see cref="ConfigFileVersion.Absent"/>) a file atomically when it still has
    /// <paramref name="expectedVersion"/>; otherwise fails with <see cref="ConfigFileErrors.Conflict"/>. Writers of one file are
    /// serialized. Returns the new version.
    /// </summary>
    /// <param name="relativePath">The file.</param>
    /// <param name="text">The new content (UTF-8).</param>
    /// <param name="expectedVersion">The version the change is based on.</param>
    /// <param name="beforeReplace">Runs under the file's lock after the version check with the current content (nothing is written when it fails), e.g. to keep a history copy.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    Task<Result<string>> WriteAsync(
        string relativePath,
        string text,
        string expectedVersion,
        Func<ConfigFileContent, CancellationToken, Task<Result>>? beforeReplace = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a file when it has <paramref name="expectedVersion"/>; with <paramref name="deleteFolder"/> its whole folder
    /// goes (a skill, whose file path stands for the folder). A file that does not exist is <see cref="ErrorType.NotFound"/>.
    /// </summary>
    Task<Result> DeleteAsync(
        string relativePath,
        string expectedVersion,
        Func<ConfigFileContent, CancellationToken, Task<Result>>? beforeDelete = null,
        bool deleteFolder = false,
        CancellationToken cancellationToken = default);

    /// <summary>True when the directory accepts new files (creates and deletes a temporary file in it).</summary>
    bool IsWritable();
}
