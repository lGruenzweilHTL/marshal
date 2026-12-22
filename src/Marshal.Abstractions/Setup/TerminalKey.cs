namespace Marshal.Abstractions.Setup;

/// <summary>The kinds of key the setup wizard reacts to.</summary>
public enum TerminalKeyKind
{
    Character,
    Enter,
    Up,
    Down,
    Backspace,
    Escape,
}

/// <summary>One key press; <see cref="Character"/> is set for <see cref="TerminalKeyKind.Character"/> only.</summary>
public readonly record struct TerminalKey(TerminalKeyKind Kind, char Character = '\0');
