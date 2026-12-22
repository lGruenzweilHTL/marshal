using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Draws the wizard's lines in the style of Clay's CLI: a gutter down the left, a marker per line kind, colors from a
/// fixed palette with Marshal's ember as the accent. Without color (<c>NO_COLOR</c>, no terminal) the same lines carry
/// no escape codes. Knows nothing about reading input.
/// </summary>
internal sealed class TerminalRenderer(ITerminal terminal)
{
    private const string Reset = "\u001b[0m";
    private const string Bold = "\u001b[1m";
    private static readonly int[] _levels = [0, 95, 135, 175, 215, 255];

    // Marshal's ember (web/src/ui/tokens.css, --constellation-accent). Gray is a fixed value: themes often turn "bright black" dark.
    private static readonly (int R, int G, int B) _ember = (255, 138, 61);
    private static readonly (int R, int G, int B) _gray = (160, 160, 160);
    private static readonly (int R, int G, int B) _yellow = (229, 192, 91);
    private static readonly (int R, int G, int B) _red = (232, 93, 93);

    /// <summary>True when the screen can be redrawn in place: a terminal that shows color.</summary>
    public bool CanRedraw => terminal.IsInteractive && terminal.Color != TerminalColor.None;

    public void Title(string title) => Line($"{Paint("┌", _gray)}  {Strong(title)}");

    /// <summary>An empty gutter line between blocks.</summary>
    public void Gap() => Line(Paint("│", _gray));

    public void Open(string question) => Line($"{Paint("◆", _ember)}  {Strong(question)}");

    /// <summary>A line inside the gutter below a question.</summary>
    public void Gutter(string text) => Line($"{Paint("│", _gray)}  {text}");

    public void Muted(string text) => Gutter(Paint(text, _gray));

    public void ChoiceEntry(string label, bool current) =>
        Line($"{Paint("│", _gray)}  {(current ? Paint("›", _ember) + " " + Paint(label, _ember) : "  " + label)}");

    /// <summary>An entry of a multiple choice: the marker shows where the cursor is, the box whether it is ticked.</summary>
    public void CheckEntry(string label, bool current, bool ticked)
    {
        string box = ticked ? "[x]" : "[ ]";
        Line($"{Paint("│", _gray)}  {(current ? Paint("›", _ember) + " " + Paint(box + " " + label, _ember) : "  " + box + " " + label)}");
    }

    /// <summary>The start of an input line; the caller reads what follows.</summary>
    public void Prompt(string text) => terminal.Write($"{Paint("│", _gray)}  {text}");

    public void Answered(string question, string answer) => Line($"{Paint("●", _ember)}  {question}  {Paint(answer, _ember)}");

    public void Skipped(string question) => Line($"{Paint("●", _ember)}  {question}  {Paint("skipped", _gray)}");

    public void Warning(string text) => Line($"{Paint("▲", _yellow)}  {Paint(text, _yellow)}");

    public void Error(string text) => Line($"{Paint("✖", _red)}  {Paint(text, _red)}");

    public void Info(string text) => Line($"{Paint("ℹ", _gray)}  {Paint(text, _gray)}");

    public void Summary(string text) => Line($"{Paint("└", _gray)}  {Strong(text)}");

    /// <summary>Moves the cursor up <paramref name="lines"/> and clears everything below (redraw in place).</summary>
    public void Rewind(int lines) => terminal.Write($"\u001b[{lines}A\r\u001b[J");

    public void Write(string text) => terminal.Write(text);

    private void Line(string text) => terminal.Write(text + "\n");

    private string Strong(string text) => terminal.Color == TerminalColor.None ? text : Bold + text + Reset;

    private string Paint(string text, (int R, int G, int B) color) => terminal.Color switch
    {
        TerminalColor.TrueColor => $"\u001b[38;2;{color.R};{color.G};{color.B}m{text}{Reset}",
        TerminalColor.Ansi256 => $"\u001b[38;5;{16 + 36 * Nearest(color.R) + 6 * Nearest(color.G) + Nearest(color.B)}m{text}{Reset}",
        _ => text,
    };

    // The index of the closest of the six levels of the 256-color cube.
    private static int Nearest(int value)
    {
        int best = 0;
        for (int i = 1; i < _levels.Length; i++)
        {
            if (Math.Abs(_levels[i] - value) < Math.Abs(_levels[best] - value))
                best = i;
        }

        return best;
    }
}
