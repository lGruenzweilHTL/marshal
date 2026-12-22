using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>Whether admins may change the configuration in the web UI: the mount, the group and the modes of <c>config/</c>.</summary>
public sealed class EditorStepTests
{
    private static Dictionary<string, SetupFile> Render(SetupDraft draft)
    {
        Result<IReadOnlyList<SetupFile>> files = new SetupRenderer(new YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example")).Render(draft, "1.2.3", null);
        Assert.True(files.IsSuccess, files.IsFailure ? files.Error.Message : "");
        return files.Value.ToDictionary(file => file.Path);
    }

    [Fact]
    public void IsAskedAfterHowMarshalIsReached_AndBeforeTheServices_WithYesAsTheDefault()
    {
        var prompter = new ScriptedSetupPrompter();

        SetupDraft draft = new SetupWizard(prompter).Run();

        Assert.Equal(["httpsPort", "configEditor", "loginProvider"], prompter.Asked.SkipWhile(id => id != "httpsPort").Take(3));
        Assert.True(draft.ConfigEditor);
    }

    [Fact]
    public void IsAlsoAskedForADemoInstance()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("demo", "y");

        new SetupWizard(prompter).Run();

        Assert.Contains("configEditor", prompter.Asked);
    }

    [Fact]
    public void Back_FromTheServices_ReturnsToTheEditorQuestion_WithTheEarlierAnswer()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("configEditor", "n", "").Script("loginProvider", "<", "");

        SetupDraft draft = new SetupWizard(prompter).Run();

        Assert.Equal(["configEditor", "loginProvider", "configEditor", "loginProvider"], prompter.Asked.SkipWhile(id => id != "configEditor").Take(4));
        Assert.False(draft.ConfigEditor);
    }

    [Fact]
    public void Yes_MountsConfigWritable_AndSharesTheFilesWithMarshalsGroup()
    {
        Dictionary<string, SetupFile> files = Render(new SetupWizard(new ScriptedSetupPrompter()).Run());

        Assert.Contains("- ./config:/config:rw\n", files["compose.yaml"].Content, StringComparison.Ordinal);
        SetupFile main = files["config/marshal.yaml"];
        Assert.Equal(SetupFileOwner.Shared, main.Owner);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead, main.Mode);
        Assert.All(files.Where(file => file.Key.StartsWith("config/", StringComparison.Ordinal)), file => Assert.Equal(SetupFileOwner.Shared, file.Value.Owner));
    }

    private static string Service(string compose)
    {
        int start = compose.IndexOf("  marshal:", StringComparison.Ordinal);
        int end = compose.IndexOf("\n\n", start, StringComparison.Ordinal);
        return compose[start..end];
    }

    [Fact]
    public void Yes_WithTheHostUsersGroup_AddsThatGroupToMarshal()
    {
        SetupDraft draft = new SetupWizard(new ScriptedSetupPrompter(), host: new HostFacts { Gid = 1001 }).Run();

        string marshal = Service(Render(draft)["compose.yaml"].Content);

        Assert.Contains("    group_add:\n      - \"1001\"\n", marshal, StringComparison.Ordinal);
        Assert.Contains("group 1001", marshal, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1654)]
    public void Yes_WithoutAHostGroup_NeedsNoGroupAdd(int? gid)
    {
        SetupDraft draft = new SetupWizard(new ScriptedSetupPrompter(), host: new HostFacts { Gid = gid }).Run();

        string marshal = Service(Render(draft)["compose.yaml"].Content);

        Assert.DoesNotContain("group_add", marshal, StringComparison.Ordinal);
        Assert.Contains("group 1654", marshal, StringComparison.Ordinal);
    }

    [Fact]
    public void No_AddsNoGroup_AndTheCommentSaysHowToSwitchToWritable()
    {
        SetupDraft draft = new SetupWizard(new ScriptedSetupPrompter().Script("configEditor", "n"), host: new HostFacts { Gid = 1001 }).Run();

        string marshal = Service(Render(draft)["compose.yaml"].Content);

        string[] code = [.. marshal.Split('\n').Where(line => !line.TrimStart().StartsWith('#'))];
        Assert.DoesNotContain(code, line => line.Contains("group_add", StringComparison.Ordinal));
        string comment = string.Join('\n', marshal.Split('\n').Where(line => line.TrimStart().StartsWith('#')));
        Assert.Contains("group_add", comment, StringComparison.Ordinal);
        Assert.Contains("sudo chown -R :1001 config", comment, StringComparison.Ordinal);
        Assert.Contains("rw", comment, StringComparison.Ordinal);
    }

    [Fact]
    public void No_WithoutAHostGroup_NamesGroup1654InTheComment_AndNeedsNoGroupAdd()
    {
        SetupDraft draft = new SetupWizard(new ScriptedSetupPrompter().Script("configEditor", "n")).Run();

        string comment = string.Join('\n', Service(Render(draft)["compose.yaml"].Content).Split('\n').Where(line => line.TrimStart().StartsWith('#')));

        Assert.Contains("sudo chown -R :1654 config", comment, StringComparison.Ordinal);
        Assert.DoesNotContain("group_add", comment, StringComparison.Ordinal);
    }

    [Fact]
    public void No_MountsConfigReadOnly_AndKeepsTheFilesWithTheOperator()
    {
        Dictionary<string, SetupFile> files = Render(new SetupWizard(new ScriptedSetupPrompter().Script("configEditor", "n")).Run());

        Assert.Contains("- ./config:/config:ro\n", files["compose.yaml"].Content, StringComparison.Ordinal);
        Assert.All(files.Where(file => file.Key.StartsWith("config/", StringComparison.Ordinal)), file => Assert.Equal(SetupFileOwner.Operator, file.Value.Owner));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead, files["config/marshal.yaml"].Mode);
    }

    [Theory]
    [InlineData("y")]
    [InlineData("n")]
    public void NeitherChoice_MountsTheInstallFilesOrSecretsIntoTheInstance(string choice)
    {
        string text = Render(new SetupWizard(new ScriptedSetupPrompter().Script("configEditor", choice).Script("provider", "anthropic").Script("anthropic_key", "sk")).Run())["compose.yaml"].Content;
        string compose = string.Join('\n', text.Split('\n').Where(line => !line.TrimStart().StartsWith('#')));

        Assert.DoesNotContain("./compose.yaml", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("./secrets", compose.Replace("file: ./secrets/", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("./update.sh", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("./caddy:/config", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void Review_ShowsTheChoice()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("configEditor", "n");

        new SetupWizard(prompter).Run();

        SetupReviewLine line = Assert.Single(prompter.Reviews[0], line => line.Id == "editor");
        Assert.Equal("no", line.Value);
    }

    [Fact]
    public void NonInteractive_TheOptionIsTheSameAsTheQuestion()
    {
        var prompter = new AnswersPrompter(new Dictionary<string, string> { ["configEditor"] = "no" }, new Dictionary<string, string>());

        SetupDraft draft = new SetupWizard(prompter).Run();

        Assert.False(draft.ConfigEditor);
        Assert.Empty(prompter.Problems);
    }
}
