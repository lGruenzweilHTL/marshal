using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed partial class TerminalRendererTests
{
    private static readonly SetupQuestion _language = new("language", "Language")
    {
        Default = "en",
        Choices = [new SetupChoice("en", "English"), new SetupChoice("de", "Deutsch")],
    };

    private const string Escape = "\u001b";

    [Fact]
    public void Begin_PrintsTitleAfterGutterCorner()
    {
        var terminal = new FakeTerminal { IsInteractive = false };

        new ConsolePrompter(terminal).Begin("Marshal setup");

        Assert.Equal("┌  Marshal setup\n", terminal.Output);
    }

    [Fact]
    public void AskChoice_WithoutTerminal_UsesNumberedPromptAndCollapsesTheAnswer()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("2");

        string value = new ConsolePrompter(terminal).Ask(_language);

        Assert.Equal("de", value);
        Assert.Equal(
            "│\n◆  Language\n│  1) English\n│  2) Deutsch\n│  Choose 1-2 [1]: \n●  Language  Deutsch\n",
            terminal.Output);
    }

    [Fact]
    public void AskChoice_EmptyInput_TakesTheDefault()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("");

        Assert.Equal("en", new ConsolePrompter(terminal).Ask(_language));
    }

    [Fact]
    public void AskChoice_NumberOutOfRange_ShowsErrorAndAsksAgain()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("7", "1");

        string value = new ConsolePrompter(terminal).Ask(_language);

        Assert.Equal("en", value);
        Assert.Contains("✖  Enter a number from 1 to 2.\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AskText_InvalidThenValid_ShowsTheProblemAndKeepsTheSecondAnswer()
    {
        var question = new SetupQuestion("haUrl", "Home Assistant URL") { Validate = value => value.StartsWith("http", StringComparison.Ordinal) ? null : "Enter a URL such as http://homeassistant.local:8123." };
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("nope", "http://ha:8123");

        string value = new ConsolePrompter(terminal).Ask(question);

        Assert.Equal("http://ha:8123", value);
        Assert.Contains("✖  Enter a URL such as http://homeassistant.local:8123.\n", terminal.Output, StringComparison.Ordinal);
        Assert.EndsWith("●  Home Assistant URL  http://ha:8123\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AskText_SkippedQuestion_CollapsesAsSkipped()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("");

        string value = new ConsolePrompter(terminal).Ask(new SetupQuestion("haUrl", "Home Assistant URL") { Hint = "empty to skip" });

        Assert.Equal("", value);
        Assert.Contains("◆  Home Assistant URL\n│  empty to skip\n│  > \n", terminal.Output, StringComparison.Ordinal);
        Assert.EndsWith("●  Home Assistant URL  skipped\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AskChoice_WithArrowKeys_MovesTheMarkerAndCollapsesInPlace()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("<Down><Enter>");

        string value = new ConsolePrompter(terminal).Ask(_language);

        Assert.Equal("de", value);
        Assert.Contains("› English", StripEscapes(terminal.Output), StringComparison.Ordinal);
        Assert.Contains("› Deutsch", StripEscapes(terminal.Output), StringComparison.Ordinal);
        Assert.Contains($"{Escape}[3A", terminal.Output, StringComparison.Ordinal); // back up over the two choices and the question
        Assert.Contains("●  Language  Deutsch", StripEscapes(terminal.Output), StringComparison.Ordinal);
    }

    [Fact]
    public void AskChoice_ArrowsStopAtTheEnds()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("<Up><Down><Down><Down><Up><Enter>");

        Assert.Equal("en", new ConsolePrompter(terminal).Ask(_language));
    }

    [Fact]
    public void AskSecret_TypedHidden_ShowsBulletsOnly()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("abc<Enter>");

        string value = new ConsolePrompter(terminal).AskSecret("haToken", "Home Assistant token", required: false);

        Assert.Equal("abc", value);
        Assert.Contains("•••", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("abc", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("●  Home Assistant token  ••••••", StripEscapes(terminal.Output), StringComparison.Ordinal);
    }

    [Fact]
    public void AskSecret_Backspace_RemovesTheLastCharacter()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.None }.Press("abx<Backspace>c<Enter>");

        Assert.Equal("abc", new ConsolePrompter(terminal).AskSecret("haToken", "Token", required: false));
    }

    [Fact]
    public void AskSecret_WithoutTerminal_ReadsALine()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("s3cret");

        Assert.Equal("s3cret", new ConsolePrompter(terminal).AskSecret("haToken", "Token", required: true));
        Assert.DoesNotContain("s3cret", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Notes_UseTheirMarkers()
    {
        var terminal = new FakeTerminal { IsInteractive = false };
        var prompter = new ConsolePrompter(terminal);

        prompter.Note(SetupNoteKind.Warning, "careful");
        prompter.Note(SetupNoteKind.Error, "broken");
        prompter.Note(SetupNoteKind.Info, "fyi");
        prompter.End("Done");

        Assert.Equal("▲  careful\n✖  broken\nℹ  fyi\n└  Done\n", terminal.Output);
    }

    [Fact]
    public void Confirm_WithoutTerminal_AcceptsYesNoAndDefault()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("n", "", "yes");
        var prompter = new ConsolePrompter(terminal);

        Assert.False(prompter.Confirm("a", "Overwrite?", defaultValue: true));
        Assert.True(prompter.Confirm("b", "Demo?", defaultValue: true));
        Assert.True(prompter.Confirm("c", "Start?", defaultValue: false));
        Assert.Contains("◆  Overwrite?\n│  y/n [Y/n]: \n●  Overwrite?  no\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void TrueColor_UsesTwentyFourBitCodesWithEmberAccent()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.TrueColor }.Press("<Enter>");

        new ConsolePrompter(terminal).Ask(_language);

        Assert.Contains($"{Escape}[38;2;255;138;61m", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("38;5;", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Ansi256_UsesTheNearestPaletteColor()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("<Enter>");

        new ConsolePrompter(terminal).Ask(_language);

        Assert.Contains($"{Escape}[38;5;209m", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("38;2;", terminal.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, TerminalColor.None)]
    [InlineData(true, TerminalColor.None)]
    public void WithoutColor_NoEscapeCodesAreWritten(bool interactive, TerminalColor color)
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = interactive, Color = color }.Type("1", "x", "", "y").Press("abc<Enter>");
        var prompter = new ConsolePrompter(terminal);

        prompter.Begin("Title");
        prompter.Ask(_language);
        prompter.Ask(new SetupQuestion("t", "Text"));
        prompter.Note(SetupNoteKind.Warning, "w");
        prompter.Note(SetupNoteKind.Error, "e");
        prompter.End("end");

        Assert.DoesNotContain(Escape, terminal.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("truecolor", null, true, TerminalColor.TrueColor)]
    [InlineData("24bit", null, true, TerminalColor.TrueColor)]
    [InlineData(null, null, true, TerminalColor.Ansi256)]
    [InlineData("truecolor", "1", true, TerminalColor.None)]
    [InlineData("truecolor", null, false, TerminalColor.None)]
    public void SystemTerminal_DetectsColorFromTheEnvironment(string? colorTerm, string? noColor, bool tty, TerminalColor expected)
    {
        var environment = new System.Collections.Hashtable();
        if (colorTerm is not null)
            environment["COLORTERM"] = colorTerm;
        if (noColor is not null)
            environment["NO_COLOR"] = noColor;

        Assert.Equal(expected, SystemTerminal.DetectColor(environment, tty));
    }

    private static string StripEscapes(string text) => EscapeCodes().Replace(text, "");

    [System.Text.RegularExpressions.GeneratedRegex("\u001b\\[[0-9;?]*[A-Za-z]")]
    private static partial System.Text.RegularExpressions.Regex EscapeCodes();
}
