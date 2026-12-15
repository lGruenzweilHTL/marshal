namespace Marshal.Core.Configuration.Editing;

/// <summary>Path rules shared by the file kinds. Paths are relative to the config directory and use <c>/</c>.</summary>
public static class ConfigPaths
{
    /// <summary>
    /// The segments of <paramref name="relativePath"/>, or <c>null</c> when the path is unsafe: empty, rooted, with backslashes
    /// or control characters, with empty, <c>.</c>, <c>..</c> or hidden (leading dot) segments. Hidden segments are refused
    /// because the editor's temporary files are hidden.
    /// </summary>
    public static string[]? Segments(string relativePath)
    {
        if (relativePath.Length == 0 || relativePath.Contains('\\', StringComparison.Ordinal) || relativePath.Any(char.IsControl))
            return null;

        string[] segments = relativePath.Split('/');
        return segments.Any(segment => segment.Length == 0 || segment[0] == '.') ? null : segments;
    }
}
