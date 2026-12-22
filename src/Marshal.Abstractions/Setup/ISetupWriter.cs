namespace Marshal.Abstractions.Setup;

/// <summary>
/// Writes the files of a setup into the output folder. Never overwrites unless told to.
/// </summary>
public interface ISetupWriter
{
    /// <summary>True when a file exists at the relative <paramref name="path"/>.</summary>
    bool Exists(string path);

    /// <summary>
    /// Writes <paramref name="file"/> (creating folders) with its mode and owner. Fails with <c>setup.exists</c> when the file
    /// exists and <paramref name="overwrite"/> is false. The result lists what could not be done exactly (an owner that needs root).
    /// </summary>
    Result<IReadOnlyList<string>> Write(SetupFile file, bool overwrite);

    /// <summary>
    /// Copies the file at <paramref name="source"/> to <paramref name="target"/> (both relative), byte for byte, with the owner and mode
    /// given. Fails when the source cannot be read or the target cannot be written; an existing target is replaced.
    /// </summary>
    Result<IReadOnlyList<string>> Copy(string source, string target, SetupFileOwner owner, UnixFileMode mode);

    /// <summary>Deletes the file at the relative <paramref name="path"/>. A file that does not exist is fine; one that cannot be deleted fails.</summary>
    Result<bool> Delete(string path);

    /// <summary>
    /// Gives the folder at the relative <paramref name="folder"/> and everything below it to the shared group with group write (folders
    /// also setgid), so the config editor of the web UI can save there. The result lists what could not be done (an owner that needs root),
    /// each with the command to run; an empty list means all done.
    /// </summary>
    Result<IReadOnlyList<string>> ShareTree(string folder);
}
