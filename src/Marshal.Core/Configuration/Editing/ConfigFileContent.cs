namespace Marshal.Core.Configuration.Editing;

/// <summary>A config file as read: its text (<c>null</c> when it does not exist) and its version.</summary>
/// <param name="Path">Path relative to the config directory, with <c>/</c> separators.</param>
/// <param name="Text">The content decoded as UTF-8, or <c>null</c> when the file does not exist.</param>
/// <param name="Version">The version of the bytes read, or <see cref="ConfigFileVersion.Absent"/>.</param>
public sealed record ConfigFileContent(string Path, string? Text, string Version)
{
    /// <summary>True when the file exists.</summary>
    public bool Exists => Text is not null;
}

/// <summary>One editable file in the config directory.</summary>
/// <param name="Path">Path relative to the config directory, with <c>/</c> separators.</param>
/// <param name="Kind">The <see cref="IConfigFileKind.Name"/> of the file.</param>
/// <param name="Version">The file's current version.</param>
public sealed record ConfigFileEntry(string Path, string Kind, string Version);
