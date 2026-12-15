namespace Marshal.Core.Configuration.Editing;

/// <summary>Replaces the characters [<paramref name="Start"/>, <paramref name="End"/>) with <paramref name="Text"/>.</summary>
internal sealed record YamlTextEdit(int Start, int End, string Text);
