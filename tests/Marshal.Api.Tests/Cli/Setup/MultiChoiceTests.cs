using System.Text.RegularExpressions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>The multiple choice question: arrow keys and space on a terminal, numbers in plain text, and the answers file.</summary>
public sealed partial class MultiChoiceTests
{
    private static readonly SetupMultiQuestion _question = new("services", "Which services?")
    {
        Choices = [new("searxng", "Web search"), new("freshrss", "RSS"), new("github", "GitHub")],
        Selected = ["freshrss"],
    };

    [GeneratedRegex("\u001b\\[[0-9;]*[A-Za-z]")]
    private static partial Regex Escapes();

    private static string Plain(string text) => Escapes().Replace(text, "");

    [Fact]
    public void WithoutTerminal_ListsTheChoicesWithMarks_AndEnterKeepsTheCurrentSelection()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("");

        IReadOnlyList<string> value = new ConsolePrompter(terminal).AskMany(_question).Value;

        Assert.Equal(["freshrss"], value);
        Assert.Contains("│  1) [ ] Web search\n│  2) [x] RSS\n│  3) [ ] GitHub\n", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("●  Which services?  RSS\n", terminal.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1,3", "searxng,github")]
    [InlineData("3 1", "searxng,github")]
    [InlineData("2", "freshrss")]
    [InlineData("none", "")]
    [InlineData("1,1", "searxng")]
    public void WithoutTerminal_TakesNumbers_InTheOrderOfTheList(string input, string expected)
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type(input);

        IReadOnlyList<string> value = new ConsolePrompter(terminal).AskMany(_question).Value;

        Assert.Equal(expected, string.Join(',', value));
    }

    [Fact]
    public void WithoutTerminal_ANumberOutOfRange_ShowsAnErrorAndAsksAgain()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("9", "x", "2");

        IReadOnlyList<string> value = new ConsolePrompter(terminal).AskMany(_question).Value;

        Assert.Equal(["freshrss"], value);
        Assert.Equal(2, terminal.Output.Split("✖  Enter numbers from 1 to 3").Length - 1);
    }

    [Fact]
    public void WithoutTerminal_TheBackInputGoesBack()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("<");

        Assert.True(new ConsolePrompter(terminal).AskMany(_question).IsBack);
    }

    [Fact]
    public void WithArrowKeys_SpaceTicksTheEntryUnderTheMarker_AndEnterConfirms()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press(" <Down><Down> <Enter>");

        // Space on the first entry ticks it; two Down and Space tick the third.
        IReadOnlyList<string> value = new ConsolePrompter(terminal).AskMany(_question).Value;

        Assert.Equal(["searxng", "freshrss", "github"], value);
        Assert.Contains("› [x] Web search", Plain(terminal.Output), StringComparison.Ordinal);
        Assert.Contains("●  Which services?  Web search, RSS, GitHub", Plain(terminal.Output), StringComparison.Ordinal);
    }

    [Fact]
    public void WithArrowKeys_SpaceTwiceUnticks()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("<Down> <Enter>");

        Assert.Empty(new ConsolePrompter(terminal).AskMany(_question).Value);
    }

    [Theory]
    [InlineData("<Escape>")]
    [InlineData("<")]
    public void WithArrowKeys_EscapeAndTheBackKeyGoBack(string keys)
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press(keys);

        Assert.True(new ConsolePrompter(terminal).AskMany(_question).IsBack);
    }

    [Fact]
    public void AnswersFile_TakesACommaListByValue_AndTheDefaultWhenMissing()
    {
        var given = new AnswersPrompter(new Dictionary<string, string> { ["services"] = "searxng, github" }, new Dictionary<string, string>());
        Assert.Equal(["searxng", "github"], given.AskMany(_question).Value);

        var missing = new AnswersPrompter(new Dictionary<string, string>(), new Dictionary<string, string>());
        Assert.Equal(["freshrss"], missing.AskMany(_question).Value);

        var none = new AnswersPrompter(new Dictionary<string, string> { ["services"] = "none" }, new Dictionary<string, string>());
        Assert.Empty(none.AskMany(_question).Value);
    }

    [Fact]
    public void AnswersFile_AnUnknownValueIsAProblem()
    {
        var prompter = new AnswersPrompter(new Dictionary<string, string> { ["services"] = "searxng,nope" }, new Dictionary<string, string>());

        IReadOnlyList<string> value = prompter.AskMany(_question).Value;

        Assert.Equal(["freshrss"], value);
        Assert.Contains("nope", Assert.Single(prompter.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void Scripted_UsesTheScriptedList_OrTheDefault()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("services", "searxng,github");
        Assert.Equal(["searxng", "github"], prompter.AskMany(_question).Value);
        Assert.Equal(["freshrss"], new ScriptedSetupPrompter().AskMany(_question).Value);
    }
}
