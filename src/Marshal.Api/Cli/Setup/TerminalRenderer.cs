using System.Text;
using System.Text.RegularExpressions;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Draws the wizard's lines in the style of Clay's CLI: a gutter down the left, a marker per line kind, colors from a
/// fixed palette with Marshal's ember as the accent. Without color (<c>NO_COLOR</c>, no terminal) the same lines carry
/// no escape codes. On a terminal, long text wraps at word boundaries under its marker, behind the gutter, and
/// <see cref="Rewind"/> counts the rows a line really took. Knows nothing about reading input.
/// </summary>
internal sealed partial class TerminalRenderer(ITerminal terminal)
{
    private const string Reset = "\u001b[0m";
    private const string Bold = "\u001b[1m";
    private static readonly int[] _levels = [0, 95, 135, 175, 215, 255];

    // Marshal's ember (web/src/ui/tokens.css, --constellation-accent). Gray is a fixed value: themes often turn "bright black" dark.
    private static readonly (int R, int G, int B) _ember = (255, 138, 61);
    private static readonly (int R, int G, int B) _gray = (160, 160, 160);
    private static readonly (int R, int G, int B) _yellow = (229, 192, 91);
    private static readonly (int R, int G, int B) _red = (232, 93, 93);

    // The screen rows of every line written, newest last: Rewind moves up by rows, not by lines.
    private readonly List<int> _rows = [];

    /// <summary>True when the screen can be redrawn in place: a terminal that shows color.</summary>
    public bool CanRedraw => terminal.IsInteractive && terminal.Color != TerminalColor.None;

    public void Title(string title) => Line($"{Paint("┌", _gray)}  {Strong(title)}");

    /// <summary>An empty gutter line between blocks.</summary>
    public void Gap() => Line(Paint("│", _gray));

    public void Open(string question) => Block(Paint("◆", _ember), 3, question, Strong);

    /// <summary>A line inside the gutter below a question.</summary>
    public void Gutter(string text) => Block(Paint("│", _gray), 3, text, plain => plain);

    public void Muted(string text) => Block(Paint("│", _gray), 3, text, plain => Paint(plain, _gray));

    public void ChoiceEntry(string label, bool current) =>
        Block(Paint("│", _gray), 5, label, plain => current ? Paint(plain, _ember) : plain, current ? Paint("›", _ember) : " ");

    /// <summary>An entry of a multiple choice: the marker shows where the cursor is, the box whether it is ticked.</summary>
    public void CheckEntry(string label, bool current, bool ticked)
    {
        string box = ticked ? "[x]" : "[ ]";
        string lead = (current ? Paint("›", _ember) : " ") + " " + (current ? Paint(box, _ember) : box);
        Block(Paint("│", _gray), 9, label, plain => current ? Paint(plain, _ember) : plain, lead);
    }

    /// <summary>The start of an input line; the caller reads what follows.</summary>
    public void Prompt(string text)
    {
        _rows.Add(1);
        _midLine = CanRedraw; // a plain prompt is finished by the terminal's own echo of Enter
        terminal.Write($"{Paint("│", _gray)}  {text}");
    }

    public void Answered(string question, string answer)
    {
        // Too long for one row: the answer moves under the question instead of breaking in the middle of a word.
        if (terminal.IsInteractive && 3 + question.Length + 2 + answer.Length >= terminal.Width)
        {
            Block(Paint("●", _ember), 3, question, plain => plain);
            int questionRows = _rows[^1];
            _rows.RemoveAt(_rows.Count - 1);
            Block(Paint("│", _gray), 3, answer, plain => Paint(plain, _ember));
            _rows[^1] += questionRows;
            return;
        }

        Line($"{Paint("●", _ember)}  {question}  {Paint(answer, _ember)}");
    }

    public void Skipped(string question) => Line($"{Paint("●", _ember)}  {question}  {Paint("skipped", _gray)}");

    public void Warning(string text) => Block(Paint("▲", _yellow), 3, text, plain => Paint(plain, _yellow));

    public void Error(string text) => Block(Paint("✖", _red), 3, text, plain => Paint(plain, _red));

    public void Info(string text) => Block(Paint("ℹ", _gray), 3, text, plain => Paint(plain, _gray));

    public void Summary(string text) => Line($"{Paint("└", _gray)}  {Strong(text)}");

    /// <summary>Moves the cursor up over the last <paramref name="lines"/> lines (a line that wrapped counts its rows) and clears everything below (redraw in place).</summary>
    public void Rewind(int lines)
    {
        int rows = 0;
        for (int i = 0; i < lines; i++)
        {
            if (_rows.Count == 0)
            {
                rows += lines - i;
                break;
            }

            rows += _rows[^1];
            _rows.RemoveAt(_rows.Count - 1);
        }

        _midLine = false;
        terminal.Write($"\u001b[{rows}A\r\u001b[J");
    }

    public void Write(string text)
    {
        _midLine = CanRedraw && !text.EndsWith('\n');
        terminal.Write(text);
    }

    // True after a prompt that was not finished with Enter (Ctrl+C): the next line must not continue on the prompt's row.
    private bool _midLine;

    private void Line(string text) => Emit(text, VisibleRows(text));

    private void Emit(string text, int rows)
    {
        _rows.Add(rows);
        if (_midLine)
            terminal.Write("\n");
        _midLine = false;
        terminal.Write(text + "\n");
    }

    // The rows a line takes: its visible characters (escape codes do not count) over the terminal width.
    private int VisibleRows(string text)
    {
        if (!terminal.IsInteractive)
            return 1;

        int visible = AnsiCode().Replace(text, "").Length;
        return Math.Max(1, (visible + terminal.Width - 1) / terminal.Width);
    }

    /// <summary>
    /// One logical line: the marker, then the text. On a terminal the text wraps at word boundaries and the next rows start
    /// under it, behind the gutter. <paramref name="lead"/> sits between the marker and the text (the arrow and box of a choice).
    /// </summary>
    private void Block(string marker, int indent, string text, Func<string, string> paint, string? lead = null)
    {
        bool wrap = terminal.IsInteractive && !text.Contains('\u001b', StringComparison.Ordinal);
        string[] rows = wrap ? Wrap(text, Math.Max(20, terminal.Width - indent - 1)) : [text];
        var line = new StringBuilder($"{marker}  ");
        if (lead is not null)
            line.Append(lead).Append(' ');
        line.Append(paint(rows[0]));
        foreach (string row in rows.Skip(1))
            line.Append('\n').Append(Paint("│", _gray)).Append(' ', indent - 1).Append(paint(row));

        Emit(line.ToString(), wrap ? rows.Length : VisibleRows(line.ToString()));
    }

    private static string[] Wrap(string text, int width)
    {
        List<string> rows = [];
        var row = new StringBuilder();
        foreach (string word in text.Split(' '))
        {
            string rest = word;
            while (rest.Length > width)
            {
                if (row.Length > 0)
                {
                    rows.Add(row.ToString());
                    row.Clear();
                }

                rows.Add(rest[..width]);
                rest = rest[width..];
            }

            if (row.Length > 0 && row.Length + 1 + rest.Length > width)
            {
                rows.Add(row.ToString());
                row.Clear();
            }

            if (row.Length > 0)
                row.Append(' ');
            row.Append(rest);
        }

        rows.Add(row.ToString());
        return [.. rows];
    }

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

    [GeneratedRegex("\u001b\\[[0-9;]*[A-Za-z]")]
    private static partial Regex AnsiCode();
}
