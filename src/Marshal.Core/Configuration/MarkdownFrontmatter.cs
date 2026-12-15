using System.Text.RegularExpressions;

namespace Marshal.Core.Configuration;

/// <summary>
/// Splits a Markdown file with YAML frontmatter (<c>---</c> lines) into the YAML and the body.
/// </summary>
public static partial class MarkdownFrontmatter
{
    /// <summary>The frontmatter YAML and the body; null when the text has no frontmatter.</summary>
    public static (string Yaml, string Body)? Split(string text)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        Match match = Pattern().Match(text);
        return match.Success ? (match.Groups[1].Value, text[match.Length..].TrimStart('\n')) : null;
    }

    /// <summary>
    /// Number of lines in front of <paramref name="body"/> (as returned by <see cref="Split"/>) in <paramref name="text"/>, so
    /// line N of the body is line N + the offset of the file. The frontmatter YAML starts at line 2, offset 1.
    /// </summary>
    public static int BodyLineOffset(string text, string body)
    {
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return normalized.AsSpan(0, Math.Max(0, normalized.Length - body.Length)).Count('\n');
    }

    /// <summary>Lines in front of the frontmatter YAML (the opening <c>---</c>).</summary>
    public const int YamlLineOffset = 1;

    [GeneratedRegex(@"\A---\n(.*?)\n?---[ \t]*(?:\n|\z)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
