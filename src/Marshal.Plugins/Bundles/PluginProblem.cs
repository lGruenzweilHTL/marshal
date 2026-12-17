namespace Marshal.Plugins.Bundles;

/// <summary>
/// One reason why a plugin or its settings are rejected. Never carries a credential.
/// </summary>
/// <param name="File">File the problem is in, relative to the plugin folder (or <c>plugins.yaml</c>).</param>
/// <param name="Path">Key path in a YAML file, or null.</param>
/// <param name="Line">1-based line, or null when unknown.</param>
/// <param name="Column">1-based column, or null when unknown.</param>
/// <param name="Message">What is wrong.</param>
public sealed record PluginProblem(string File, string? Path, int? Line, int? Column, string Message)
{
    /// <summary><c>file:line:column: path message</c>, without the unknown parts.</summary>
    public override string ToString()
    {
        string position = Line is null ? File : Column is null ? $"{File}:{Line}" : $"{File}:{Line}:{Column}";
        return Path is null ? $"{position}: {Message}" : $"{position}: {Path} {Message}";
    }
}
