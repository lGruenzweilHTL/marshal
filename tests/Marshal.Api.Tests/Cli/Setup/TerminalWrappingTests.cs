using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class TerminalWrappingTests
{
    private const string Long = "No NVIDIA GPU was found, so qwen3:8b and qwen3:30b run on the CPU. Replies will be slow, voice answers may take a minute.";

    private static string Plain(string text)
    {
        var result = new System.Text.StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '\u001b')
            {
                result.Append(text[i]);
                continue;
            }

            while (i < text.Length && !char.IsLetter(text[i]))
                i++;
        }

        return result.ToString();
    }

    [Fact]
    public void LongWarning_OnATerminal_WrapsAtWordsAndKeepsTheGutter()
    {
        var terminal = new FakeTerminal { IsInteractive = true, Width = 40 };

        new TerminalRenderer(terminal).Warning(Long);

        string[] rows = terminal.Output.TrimEnd('\n').Split('\n');
        Assert.True(rows.Length > 2);
        Assert.StartsWith("▲  ", rows[0], StringComparison.Ordinal);
        Assert.All(rows.Skip(1), row => Assert.StartsWith("│  ", row, StringComparison.Ordinal));
        Assert.All(rows, row => Assert.True(row.Length < 40, row));
        Assert.Equal(Long, string.Join(" ", rows.Select(row => row[3..])));
    }

    [Fact]
    public void LongText_WithoutATerminal_StaysOneLine()
    {
        var terminal = new FakeTerminal { IsInteractive = false, Width = 40 };

        new TerminalRenderer(terminal).Warning(Long);

        Assert.Equal($"▲  {Long}\n", terminal.Output);
    }

    [Fact]
    public void Rewind_MovesUpByTheRowsThatWrappedLinesTook()
    {
        var terminal = new FakeTerminal { IsInteractive = true, Width = 40, Color = TerminalColor.None };
        var renderer = new TerminalRenderer(terminal);
        renderer.Open("Question");
        renderer.Muted(Long);
        int rows = terminal.Output.Count(c => c == '\n');

        renderer.Rewind(2);

        Assert.EndsWith($"\u001b[{rows}A\r\u001b[J", terminal.Output, StringComparison.Ordinal);
        Assert.True(rows > 2);
    }

    [Fact]
    public void LongChoice_IndentsUnderItsLabel()
    {
        var terminal = new FakeTerminal { IsInteractive = true, Width = 40 };

        new TerminalRenderer(terminal).ChoiceEntry("Only on my network: Marshal serves HTTPS itself (certificate warning)", current: true);

        string[] rows = terminal.Output.TrimEnd('\n').Split('\n');
        Assert.StartsWith("│  › Only", rows[0], StringComparison.Ordinal);
        Assert.StartsWith("│    ", rows[1], StringComparison.Ordinal);
    }

    [Fact]
    public void LongAnswer_MovesUnderTheQuestionAndRewindCountsBothRows()
    {
        var terminal = new FakeTerminal { IsInteractive = true, Width = 40 };
        var renderer = new TerminalRenderer(terminal);

        renderer.Answered("How do you open Marshal in a browser?", "Only on my network: Marshal serves HTTPS itself");

        string[] rows = terminal.Output.TrimEnd('\n').Split('\n');
        Assert.StartsWith("●  How do you open", rows[0], StringComparison.Ordinal);
        Assert.All(rows.Skip(1), row => Assert.StartsWith("│  ", row, StringComparison.Ordinal));
        Assert.All(rows, row => Assert.True(row.Length < 40, row));
        renderer.Rewind(1);
        Assert.EndsWith($"\u001b[{rows.Length}A\r\u001b[J", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void ALineAfterAnUnfinishedPrompt_StartsOnItsOwnRow()
    {
        var terminal = new FakeTerminal { IsInteractive = true, Color = TerminalColor.Ansi256 };
        var renderer = new TerminalRenderer(terminal);

        renderer.Prompt("> ");
        renderer.Summary("Cancelled; nothing was written.");

        Assert.Equal("│  > \n└  Cancelled; nothing was written.\n", Plain(terminal.Output));
    }

    [Fact]
    public void ALineAfterAFinishedLine_GetsNoExtraBreak()
    {
        var terminal = new FakeTerminal { IsInteractive = true, Color = TerminalColor.Ansi256 };
        var renderer = new TerminalRenderer(terminal);

        renderer.Prompt("> ");
        renderer.Write("\n");
        renderer.Summary("Done");

        Assert.Equal("│  > \n└  Done\n", Plain(terminal.Output));
    }
}
