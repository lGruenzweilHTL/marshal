using System.Collections;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The real terminal: <see cref="Console"/> with keys read raw, and the color level taken from <c>COLORTERM</c> and <c>NO_COLOR</c>.
/// </summary>
internal sealed class SystemTerminal(IDictionary environment) : ITerminal
{
    public bool IsInteractive { get; } = !Console.IsInputRedirected && !Console.IsOutputRedirected;

    public TerminalColor Color { get; } = DetectColor(environment, !Console.IsOutputRedirected);

    public int Width => IsInteractive && Console.WindowWidth > 0 ? Console.WindowWidth : 80;

    /// <summary>
    /// No color with <c>NO_COLOR</c> set (any value) or without a terminal; 24-bit when <c>COLORTERM</c> says <c>truecolor</c>
    /// or <c>24bit</c>; the nearest 256-color code otherwise.
    /// </summary>
    public static TerminalColor DetectColor(IDictionary environment, bool isTerminal)
    {
        if (!isTerminal || environment["NO_COLOR"] is string { Length: > 0 })
            return TerminalColor.None;

        return environment["COLORTERM"] is string term && (term.Contains("truecolor", StringComparison.OrdinalIgnoreCase) || term.Contains("24bit", StringComparison.OrdinalIgnoreCase))
            ? TerminalColor.TrueColor
            : TerminalColor.Ansi256;
    }

    public void Write(string text) => Console.Out.Write(text);

    public TerminalKey ReadKey()
    {
        ConsoleKeyInfo key = Console.ReadKey(intercept: true);
        return key.Key switch
        {
            ConsoleKey.Enter => new TerminalKey(TerminalKeyKind.Enter),
            ConsoleKey.UpArrow => new TerminalKey(TerminalKeyKind.Up),
            ConsoleKey.DownArrow => new TerminalKey(TerminalKeyKind.Down),
            ConsoleKey.Backspace => new TerminalKey(TerminalKeyKind.Backspace),
            ConsoleKey.Escape => new TerminalKey(TerminalKeyKind.Escape),
            _ when key.KeyChar == '\u0003' => throw new OperationCanceledException(),
            _ when !char.IsControl(key.KeyChar) => new TerminalKey(TerminalKeyKind.Character, key.KeyChar),
            _ => ReadKey(),
        };
    }

    public string? ReadLine() => Console.In.ReadLine();
}
