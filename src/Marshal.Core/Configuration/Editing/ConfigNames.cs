namespace Marshal.Core.Configuration.Editing;

internal static class ConfigNames
{
    /// <summary>Lowercase letters, digits, hyphens and underscores; starts with a letter or digit; at most 64 characters.</summary>
    public static bool IsSimple(string name) =>
        name.Length is > 0 and <= 64 && (char.IsAsciiLetterLower(name[0]) || char.IsAsciiDigit(name[0]))
        && name.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character is '-' or '_');
}
