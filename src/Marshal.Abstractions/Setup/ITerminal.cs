namespace Marshal.Abstractions.Setup;

/// <summary>
/// The terminal the setup wizard talks to: text out, keys and lines in, and what the terminal can show.
/// </summary>
public interface ITerminal
{
    /// <summary>True when input and output are a terminal, so keys can be read one at a time and the screen can be redrawn.</summary>
    bool IsInteractive { get; }

    /// <summary>The colors to use; <see cref="TerminalColor.None"/> without a terminal or with <c>NO_COLOR</c> set.</summary>
    TerminalColor Color { get; }

    /// <summary>Width in columns (80 when unknown).</summary>
    int Width { get; }

    /// <summary>Writes <paramref name="text"/> as is (it may hold escape codes and line breaks).</summary>
    void Write(string text);

    /// <summary>Waits for one key without echoing it.</summary>
    TerminalKey ReadKey();

    /// <summary>Reads one line (null at the end of the input).</summary>
    string? ReadLine();
}
