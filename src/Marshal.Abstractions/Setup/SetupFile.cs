namespace Marshal.Abstractions.Setup;

/// <summary>Who owns a written file.</summary>
public enum SetupFileOwner
{
    /// <summary>The user who runs the wizard (or <c>--host-uid</c>): files the operator edits.</summary>
    Operator,

    /// <summary>The user Marshal runs as in the image: secret files.</summary>
    Application,

    /// <summary>
    /// The operator owns it and the operator's primary group (Marshal's group for an install as root) can write it (<c>config/</c> with the config editor on).
    /// Its folders get group write and setgid, so a file Marshal writes there keeps that group.
    /// </summary>
    Shared,
}

/// <summary>One file the wizard writes, relative to the output folder.</summary>
/// <param name="Path">Relative path with <c>/</c> separators.</param>
/// <param name="Content">The text content.</param>
/// <param name="Owner">Who owns the file.</param>
/// <param name="Mode">Unix mode (for example <c>0b110_000_000</c> for 600).</param>
public sealed record SetupFile(string Path, string Content, SetupFileOwner Owner, UnixFileMode Mode);
