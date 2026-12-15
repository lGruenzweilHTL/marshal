namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// One problem found when checking the text of a config file without loading it. Never carries a secret value.
/// </summary>
/// <param name="Path">Key path (<c>risk[1].tier</c>, <c>satellites.kitchen.verbosity</c>), or <c>null</c> for a file-level problem.</param>
/// <param name="Line">1-based line in the file, or <c>null</c> when unknown.</param>
/// <param name="Column">1-based column in the file, or <c>null</c> when unknown.</param>
/// <param name="Message">What is wrong, without the file name and key path.</param>
public sealed record ConfigValidationError(string? Path, int? Line, int? Column, string Message)
{
    /// <inheritdoc />
    public override string ToString() => $"{(Path is null ? "" : Path + " ")}{Message}{(Line is { } line ? $" (line {line})" : "")}";
}
