namespace Marshal.Core.Configuration.Migrations;

/// <summary>The text files of the config directory in memory, with the ones a migration changed. Paths use <c>/</c> and are relative to the directory.</summary>
public sealed class ConfigFolder(IReadOnlyDictionary<string, string> files)
{
    private readonly Dictionary<string, string> _current = new(files, StringComparer.Ordinal);

    /// <summary>The paths of all files.</summary>
    public IReadOnlyCollection<string> Paths => _current.Keys;

    /// <summary>The text of <paramref name="path"/>, or <c>null</c> when the file does not exist.</summary>
    public string? Read(string path) => _current.GetValueOrDefault(path);

    /// <summary>Sets the text of <paramref name="path"/>, creating the file when it does not exist.</summary>
    public void Write(string path, string text) => _current[path] = text;

    /// <summary>All files as they are now.</summary>
    public IReadOnlyDictionary<string, string> Files => _current;

    /// <summary>The files whose text differs from the start (or that were created).</summary>
    public IReadOnlyDictionary<string, string> Changed => _current
        .Where(file => !files.TryGetValue(file.Key, out string? original) || original != file.Value)
        .ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal);
}
