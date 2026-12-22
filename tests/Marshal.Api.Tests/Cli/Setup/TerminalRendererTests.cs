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

        string value = new ConsolePrompter(terminal).Ask(_language).Value;

        Assert.Equal("de", value);
        Assert.Equal(
            "│\n◆  Language\n│  1) English\n│  2) Deutsch\n│  Choose 1-2 [1] (< goes back): \n●  Language  Deutsch\n",
            terminal.Output);
    }

    [Fact]
    public void AskChoice_EmptyInput_TakesTheDefault()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("");

        Assert.Equal("en", new ConsolePrompter(terminal).Ask(_language).Value);
    }

    [Fact]
    public void AskChoice_NumberOutOfRange_ShowsErrorAndAsksAgain()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("7", "1");

        string value = new ConsolePrompter(terminal).Ask(_language).Value;

        Assert.Equal("en", value);
        Assert.Contains("✖  Enter a number from 1 to 2.\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AskText_InvalidThenValid_ShowsTheProblemAndKeepsTheSecondAnswer()
    {
        var question = new SetupQuestion("haUrl", "Home Assistant URL") { Validate = value => value.StartsWith("http", StringComparison.Ordinal) ? null : "Enter a URL such as http://homeassistant.local:8123." };
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("nope", "http://ha:8123");

        string value = new ConsolePrompter(terminal).Ask(question).Value;

        Assert.Equal("http://ha:8123", value);
        Assert.Contains("✖  Enter a URL such as http://homeassistant.local:8123.\n", terminal.Output, StringComparison.Ordinal);
        Assert.EndsWith("●  Home Assistant URL  http://ha:8123\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AskText_SkippedQuestion_CollapsesAsSkipped()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("");

        string value = new ConsolePrompter(terminal).Ask(new SetupQuestion("haUrl", "Home Assistant URL") { Hint = "empty to skip" }).Value;

        Assert.Equal("", value);
        Assert.Contains("◆  Home Assistant URL\n│  empty to skip\n│  > \n", terminal.Output, StringComparison.Ordinal);
        Assert.EndsWith("●  Home Assistant URL  skipped\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AskChoice_WithArrowKeys_MovesTheMarkerAndCollapsesInPlace()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("<Down><Enter>");

        string value = new ConsolePrompter(terminal).Ask(_language).Value;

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

        Assert.Equal("en", new ConsolePrompter(terminal).Ask(_language).Value);
    }

    [Fact]
    public void AskSecret_TypedHidden_ShowsBulletsOnly()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("abc<Enter>");

        string value = new ConsolePrompter(terminal).AskSecret("haToken", "Home Assistant token", required: false, hasCurrent: false).Value;

        Assert.Equal("abc", value);
        Assert.Contains("•••", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("abc", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("●  Home Assistant token  ••••••", StripEscapes(terminal.Output), StringComparison.Ordinal);
    }

    [Fact]
    public void AskSecret_Backspace_RemovesTheLastCharacter()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.None }.Press("abx<Backspace>c<Enter>");

        Assert.Equal("abc", new ConsolePrompter(terminal).AskSecret("haToken", "Token", required: false, hasCurrent: false).Value);
    }

    [Fact]
    public void AskSecret_WithoutTerminal_ReadsALine()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("s3cret");

        Assert.Equal("s3cret", new ConsolePrompter(terminal).AskSecret("haToken", "Token", required: true, hasCurrent: false).Value);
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

        Assert.False(prompter.Confirm("a", "Overwrite?", defaultValue: true).Value);
        Assert.True(prompter.Confirm("b", "Demo?", defaultValue: true).Value);
        Assert.True(prompter.Confirm("c", "Start?", defaultValue: false).Value);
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
        // With a terminal everything is typed as keys, without one as lines.
        var terminal = new FakeTerminal { IsInteractive = interactive, Color = color };
        if (interactive)
            terminal.Press("1<Enter>x<Enter><Enter><Enter>");
        else
            terminal.Type("1", "x", "", "");
        var prompter = new ConsolePrompter(terminal);

        prompter.Begin("Title");
        prompter.Ask(_language);
        prompter.Ask(new SetupQuestion("t", "Text"));
        prompter.Warn("w", "careful", canRetry: true);
        prompter.Review([new SetupReviewLine("a", "A", "b")]);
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

    [Fact]
    public void Back_WithEscapeOnAColorTerminal_LeavesTheChoice()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("<Escape>");

        SetupReply<string> reply = new ConsolePrompter(terminal).Ask(_language);

        Assert.True(reply.IsBack);
    }

    [Fact]
    public void Back_WithEscapeWhileTypingText_LeavesTheQuestion()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.None }.Press("htt<Escape>");

        SetupReply<string> reply = new ConsolePrompter(terminal).Ask(new SetupQuestion("haUrl", "Home Assistant URL"));

        Assert.True(reply.IsBack);
    }

    [Fact]
    public void Text_TypedWithKeys_IsEchoedAndAnswered()
    {
        FakeTerminal terminal = new FakeTerminal { Color = TerminalColor.None }.Press("ab<Backspace>c<Enter>");

        SetupReply<string> reply = new ConsolePrompter(terminal).Ask(new SetupQuestion("t", "Text"));

        Assert.Equal("ac", reply.Value);
        Assert.Contains("●  Text  ac\n", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Back_WithTheLessThanInputWithoutATerminal_LeavesEveryKindOfQuestion()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("<", "<", "<", "<");
        var prompter = new ConsolePrompter(terminal);

        Assert.True(prompter.Ask(_language).IsBack);
        Assert.True(prompter.Ask(new SetupQuestion("t", "Text")).IsBack);
        Assert.True(prompter.Confirm("c", "Sure?", defaultValue: true).IsBack);
        Assert.True(prompter.AskSecret("s", "Secret", required: true, hasCurrent: false).IsBack);
        Assert.DoesNotContain(Escape, terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Secret_WithACurrentValue_KeepsItOnEmptyInputWithoutShowingIt()
    {
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("");

        SetupReply<string> reply = new ConsolePrompter(terminal).AskSecret("ha_token", "Token", required: true, hasCurrent: true);

        Assert.False(reply.IsBack);
        Assert.Equal("", reply.Value);
        Assert.Contains("Enter keeps", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Choice_WithCustomEntry_AsksForTheTextAndKeepsAnEarlierCustomAnswerSelectable()
    {
        var question = new SetupQuestion("fastModel", "Fast model")
        {
            Default = "my-model",
            AllowCustom = true,
            Choices = [new SetupChoice("a", "a"), new SetupChoice("b", "b")],
        };
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("");
        Assert.Equal("my-model", new ConsolePrompter(terminal).Ask(question).Value);
        Assert.Contains("1) my-model", terminal.Output, StringComparison.Ordinal);

        FakeTerminal other = new FakeTerminal { IsInteractive = false }.Type("4", "typed-model");
        Assert.Equal("typed-model", new ConsolePrompter(other).Ask(question).Value);
        Assert.Contains("4) Other…", other.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Warn_OffersContinueTryAgainAndGoBack_AndEscGoesBack()
    {
        FakeTerminal plain = new FakeTerminal { IsInteractive = false }.Type("1", "2", "3", "<");
        var prompter = new ConsolePrompter(plain);

        Assert.Equal(SetupWarningChoice.Continue, prompter.Warn("ha", "Home Assistant refused the token.", canRetry: true));
        Assert.Equal(SetupWarningChoice.Retry, prompter.Warn("ha", "x", canRetry: true));
        Assert.Equal(SetupWarningChoice.Back, prompter.Warn("ha", "x", canRetry: true));
        Assert.Equal(SetupWarningChoice.Back, prompter.Warn("ha", "x", canRetry: true));
        Assert.Contains("▲  Home Assistant refused the token.\n", plain.Output, StringComparison.Ordinal);
        Assert.Contains("2) Try again", plain.Output, StringComparison.Ordinal);

        FakeTerminal noRetry = new FakeTerminal { IsInteractive = false }.Type("2");
        Assert.Equal(SetupWarningChoice.Back, new ConsolePrompter(noRetry).Warn("gpu", "Slow.", canRetry: false));
        Assert.DoesNotContain("Try again", noRetry.Output, StringComparison.Ordinal);

        FakeTerminal keys = new FakeTerminal { Color = TerminalColor.Ansi256 }.Press("<Escape>");
        Assert.Equal(SetupWarningChoice.Back, new ConsolePrompter(keys).Warn("ha", "x", canRetry: true));
    }

    [Fact]
    public void Review_ListsTheLines_AndReturnsTheChosenIdOrEmptyToWrite()
    {
        SetupReviewLine[] lines = [new("models", "Model provider", "Ollama"), new("models", "Fast model", "qwen3:8b"), new("reach", "Reached by", "LAN")];
        FakeTerminal terminal = new FakeTerminal { IsInteractive = false }.Type("3", "");
        var prompter = new ConsolePrompter(terminal);

        Assert.Equal("reach", prompter.Review(lines).Value);
        Assert.Equal("", prompter.Review(lines).Value);
        Assert.Contains("1) Model provider: Ollama", terminal.Output, StringComparison.Ordinal);
        Assert.Contains("4) Write the files", terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void AnswersPrompter_NeverGoesBack_AndAcceptsWarnings()
    {
        var prompter = new AnswersPrompter(new Dictionary<string, string>(), new Dictionary<string, string>());

        Assert.Equal(SetupWarningChoice.Continue, prompter.Warn("ha", "x", canRetry: true));
        Assert.Equal("", prompter.Review([]).Value);
        Assert.False(prompter.Ask(new SetupQuestion("t", "T") { Default = "d" }).IsBack);
    }

    private static string StripEscapes(string text) => EscapeCodes().Replace(text, "");

    [System.Text.RegularExpressions.GeneratedRegex("\u001b\\[[0-9;?]*[A-Za-z]")]
    private static partial System.Text.RegularExpressions.Regex EscapeCodes();
}
