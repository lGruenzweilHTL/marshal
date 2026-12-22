using System.Text;
using Marshal.Abstractions.Setup;

namespace Marshal.Testing;

/// <summary>A terminal that records everything written and plays back scripted keys and lines.</summary>
public sealed class FakeTerminal : ITerminal
{
    private readonly StringBuilder _output = new();
    private readonly Queue<TerminalKey> _keys = new();
    private readonly Queue<string> _lines = new();

    public bool IsInteractive { get; set; } = true;

    public TerminalColor Color { get; set; } = TerminalColor.None;

    public int Width { get; set; } = 80;

    /// <summary>Everything written so far.</summary>
    public string Output => _output.ToString();

    public void Write(string text) => _output.Append(text);

    public TerminalKey ReadKey() => _keys.Count > 0 ? _keys.Dequeue() : throw new InvalidOperationException("The fake terminal has no more keys.");

    public string? ReadLine() => _lines.Count > 0 ? _lines.Dequeue() : null;

    /// <summary>Queues keys: characters, or the names <c>Enter</c>, <c>Up</c>, <c>Down</c>, <c>Backspace</c>, <c>Escape</c> in angle brackets, e.g. <c>"&lt;Down&gt;&lt;Enter&gt;"</c>.</summary>
    public FakeTerminal Press(string keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            if (keys[i] == '<' && keys.IndexOf('>', i) is var end and > 0 && Enum.TryParse(keys[(i + 1)..end], out TerminalKeyKind kind))
            {
                _keys.Enqueue(new TerminalKey(kind));
                i = end;
            }
            else
            {
                _keys.Enqueue(new TerminalKey(TerminalKeyKind.Character, keys[i]));
            }
        }

        return this;
    }

    /// <summary>Queues lines for <see cref="ReadLine"/>.</summary>
    public FakeTerminal Type(params string[] lines)
    {
        foreach (string line in lines)
            _lines.Enqueue(line);
        return this;
    }
}
