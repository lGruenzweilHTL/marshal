namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// Builds <see cref="ConfigValidationError"/>s from the existing validation outputs (secret findings, validation messages
/// that start with a key path) and finds their position in the text.
/// </summary>
public static class ConfigErrors
{
    /// <summary>
    /// A literal secret finding. Key path findings are located in <paramref name="yaml"/>; findings of
    /// <see cref="IConfigSecretScanner.ScanText"/> (<c>line N</c>) carry their line. Never carries the value.
    /// </summary>
    /// <param name="finding">The finding.</param>
    /// <param name="yaml">The YAML the finding's key path refers to.</param>
    /// <param name="lineOffset">Lines before <paramref name="yaml"/> in the file (frontmatter starts after the opening <c>---</c>).</param>
    public static ConfigValidationError FromFinding(ConfigSecretFinding finding, string yaml, int lineOffset = 0)
    {
        if (TextLine(finding) is { } line)
            return new ConfigValidationError(null, line + lineOffset, null, finding.Problem);

        (int? foundLine, int? column) = YamlKeyLocator.FindOrNull(yaml, finding.KeyPath, lineOffset);
        return new ConfigValidationError(finding.KeyPath, foundLine, column, finding.Problem);
    }

    /// <summary>A finding of <see cref="IConfigSecretScanner.ScanText"/> in a text whose first line is file line <c>lineOffset + 1</c>.</summary>
    public static ConfigValidationError FromTextFinding(ConfigSecretFinding finding, int lineOffset) =>
        new(null, (TextLine(finding) ?? 0) + lineOffset, null, finding.Problem);

    /// <summary>A validation message that may start with a key path (<c>risk[1].tier must be safe.</c>).</summary>
    public static ConfigValidationError FromMessage(string message, string yaml, int lineOffset = 0)
    {
        (string? path, string rest) = YamlKeyLocator.SplitMessage(message);
        (int? line, int? column) = YamlKeyLocator.FindOrNull(yaml, path, lineOffset);
        return new ConfigValidationError(path, line, column, rest);
    }

    /// <summary>An error at a known top-level key of <paramref name="yaml"/>.</summary>
    public static ConfigValidationError At(string? path, string message, string yaml, int lineOffset = 0)
    {
        (int? line, int? column) = YamlKeyLocator.FindOrNull(yaml, path, lineOffset);
        return new ConfigValidationError(path, line, column, message);
    }

    private static int? TextLine(ConfigSecretFinding finding) =>
        finding.KeyPath.StartsWith("line ", StringComparison.Ordinal) && int.TryParse(finding.KeyPath.AsSpan(5), out int line) ? line : null;
}
