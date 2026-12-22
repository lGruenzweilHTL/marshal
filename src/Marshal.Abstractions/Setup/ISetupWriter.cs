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
    /// Gives the folder at the relative <paramref name="folder"/> and everything below it to the shared group with group write (folders
    /// also setgid), so the config editor of the web UI can save there. The result lists what could not be done (an owner that needs root),
    /// each with the command to run; an empty list means all done.
    /// </summary>
    Result<IReadOnlyList<string>> ShareTree(string folder);
}
