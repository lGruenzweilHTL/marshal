namespace Marshal.Abstractions.Setup;

/// <summary>How many colors a terminal shows; <see cref="None"/> means plain text without escape codes.</summary>
public enum TerminalColor
{
    None,
    Ansi256,
    TrueColor,
}
