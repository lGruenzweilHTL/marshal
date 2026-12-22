using Marshal.Abstractions;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>
/// Changing the settings of an install changes what the answers changed and nothing else: what the operator tuned in the web UI
/// (macros, power switches, role mappings, prices) stays, in entries that are changed and in entries that are not.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class SetupChangeMergeTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private static readonly string _templates = Path.Combine(AppContext.BaseDirectory, "templates", "plugins");
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-merge-").FullName;
    private readonly string _out;
    private FakeTerminal _terminal = new() { IsInteractive = false };

    public SetupChangeMergeTests() => _out = Path.Combine(_root, "install");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Install(params string[] args)
    {
        _terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(_terminal, new StringReader(""), new InitEnvironment(_example, null, "1.2.3", (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);
        int exit = command.Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna", "--host-gid", "1000", "--used-ports", "22", .. args]);
        Assert.True(exit == 0, _terminal.Output);
    }

    private ConfigDocument Config() => ConfigDocument.Parse(Text())!;

    private string Text() => File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml"));

    private void Edit(Func<string, string> change)
    {
        string path = Path.Combine(_out, "config", "marshal.yaml");
        string before = File.ReadAllText(path);
        string after = change(before);
        Assert.NotEqual(before, after);
        File.WriteAllText(path, after);
    }

    // The answers of the install, changed by the test, applied as `marshal init` would.
    private SetupChangeResult Change(Action<SetupDraft> change)
    {
        ExistingInstall existing = SetupStateReader.Read(_out).Value;
        SetupDraft updated = SetupStateReader.Read(_out).Value.Draft;
        change(updated);
        var writer = new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => true, 1000);
        var applier = new SetupChange(new YamlTextPatcher(), writer, _out, _example, _templates, () => new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Result<SetupChangeResult> result = applier.Apply(existing, updated);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : "");
        return result.Value;
    }

    private static ServiceAnswers Answers(params (string Key, string Value)[] values)
    {
        var item = new ServiceAnswers();
        foreach ((string key, string value) in values)
            item.Set(key, value);
        return item;
    }

    [Fact]
    public void AddingASecondPrinter_KeepsTheMacrosOfTheFirst()
    {
        Install("--services", "printers", "--printer-name", "voron", "--printer-url", "http://voron.lan:7125");
        Edit(text => text.Replace("url: http://voron.lan:7125", "url: http://voron.lan:7125\n    powerSwitch: switch.voron\n    macros:\n      - PREHEAT", StringComparison.Ordinal));

        Change(draft => draft.Data("printers").Items.Add(Answers(("printerName", "ender"), ("printerUrl", "http://ender.lan:7125"))));

        string text = Text();
        Assert.Contains("powerSwitch: switch.voron", text, StringComparison.Ordinal);
        Assert.Contains("- PREHEAT", text, StringComparison.Ordinal);
        Assert.Contains("name: ender", text, StringComparison.Ordinal);
        Assert.Contains("http://ender.lan:7125", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ChangingThePrinterUrl_KeepsWhatTheInstallerDoesNotKnow()
    {
        Install("--services", "printers", "--printer-name", "voron", "--printer-url", "http://voron.lan:7125");
        Edit(text => text.Replace("url: http://voron.lan:7125", "url: http://voron.lan:7125\n    powerSwitch: switch.voron", StringComparison.Ordinal));

        Change(draft => draft.Data("printers").Items[0].Set("printerUrl", "http://voron.lan:7126"));

        string text = Text();
        Assert.Contains("http://voron.lan:7126", text, StringComparison.Ordinal);
        Assert.Equal("http://voron.lan:7126", Config().Text("printers[0].url"));
        Assert.Contains("powerSwitch: switch.voron", text, StringComparison.Ordinal);
    }

    [Fact]
    public void RemovingAPrinterInTheWizard_RemovesOnlyThatOne()
    {
        Install("--services", "printers", "--printer-name", "voron", "--printer-url", "http://voron.lan:7125");
        Change(draft => draft.Data("printers").Items.Add(Answers(("printerName", "ender"), ("printerUrl", "http://ender.lan:7125"))));
        Edit(text => text.Replace("url: http://ender.lan:7125", "url: http://ender.lan:7125\n    powerSwitch: switch.ender", StringComparison.Ordinal));

        Change(draft => draft.Data("printers").Items.RemoveAt(0));

        string text = Text();
        Assert.Single(Config().Items("printers"));
        Assert.Equal("ender", Config().Text("printers[0].name"));
        Assert.Contains("powerSwitch: switch.ender", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AddingASecondCalDavAccount_KeepsTheFirstAsItIs()
    {
        Install("--services", "caldav", "--caldav-account", "home", "--caldav-url", "https://cloud.example.org/dav/", "--caldav-user", "me", "--secret", $"caldav_home={Secret("pw")}");
        Edit(text => text.Replace("username: me", "username: me\n        calendars:\n          - personal", StringComparison.Ordinal));

        Change(draft =>
        {
            draft.Data("caldav").Items.Add(Answers(("caldavAccount", "work"), ("caldavUrl", "https://work.example.org/dav/"), ("caldavUser", "you")));
            draft.Secrets["caldav_work"] = "pw2";
        });

        string text = Text();
        Assert.Contains("- personal", text, StringComparison.Ordinal);
        Assert.Contains("work:", text, StringComparison.Ordinal);
        Assert.Contains("https://work.example.org/dav/", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AddingAGitHubRepository_KeepsTheOthers()
    {
        Install("--services", "github", "--github-repo", "me/homelab", "--github-id", "homelab", "--secret", $"github_pat={Secret("pat")}");

        Change(draft => draft.Data("github").Items.Add(Answers(("githubRepo", "me/other"), ("githubId", "other"))));

        string text = Text();
        Assert.Contains("homelab: me/homelab", text, StringComparison.Ordinal);
        Assert.Contains("other: me/other", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ChangingTheSsoGroup_KeepsTheRoleMappingsOfTheOperator()
    {
        Install("--reach", "domain", "--public-domain", "marshal.example.com", "--services", "sso", "--oidc-authority", "https://auth.example.com/", "--secret", $"oidc_client={Secret("s")}");
        Edit(text => text.Replace("        marshal-admins: admin", "        marshal-admins: admin\n        family: user", StringComparison.Ordinal));

        Change(draft => draft.Data("sso").Set("oidcAdminGroup", "bosses"));

        string text = Text();
        Assert.Contains("family: user", text, StringComparison.Ordinal);
        Assert.Contains("bosses: admin", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ChangingTheModelNames_KeepsThePricesAndTheContextLengthOfTheOperator()
    {
        Install("--provider", "anthropic", "--secret", $"anthropic_key={Secret("sk-ant-x")}");
        Edit(text => text.Replace("contextLength: 200000", "contextLength: 100000", StringComparison.Ordinal));

        Change(draft => draft.FastModel = "claude-haiku-5-5");

        string text = Text();
        Assert.Contains("claude-haiku-5-5", text, StringComparison.Ordinal);
        Assert.Equal("100000", Config().Text("models.fast.contextLength"));
        Assert.Equal("100000", Config().Text("models.standard.contextLength"));
    }

    [Fact]
    public void ChangingTheHttpsNames_KeepsThePortOfTheOperator()
    {
        Install();
        Edit(text => text.Replace("port: 8443", "port: 8444", StringComparison.Ordinal));

        Change(draft => draft.LocalNames = [.. draft.LocalNames, "extra.lan"]);

        string text = Text();
        Assert.Contains("extra.lan", text, StringComparison.Ordinal);
        Assert.Contains("port: 8444", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInstallWithoutTheCertificate_GetsItWhenTheAnswersTurnItOn()
    {
        Install("--reach", "lan");
        string path = Path.Combine(_out, "config", "marshal.yaml");
        string[] lines = File.ReadAllLines(path);
        int start = Array.FindIndex(lines, line => line.TrimStart().StartsWith("localCertificate:", StringComparison.Ordinal));
        Assert.True(start >= 0, "the fresh install has the certificate");
        int end = start + 1;
        while (end < lines.Length && lines[end].StartsWith("    ", StringComparison.Ordinal))
            end++;
        File.WriteAllLines(path, lines.Take(start).Concat(lines.Skip(end)));
        Assert.False(Config().Has("http.localCertificate"));

        ExistingInstall existing = SetupStateReader.Read(_out).Value;
        existing.Draft.LocalCertificate = false; // what a 0.2.0 install is read as
        SetupDraft updated = SetupStateReader.Read(_out).Value.Draft;
        updated.LocalCertificate = true;
        updated.LocalNames = ["box.lan"];
        var applier = new SetupChange(new YamlTextPatcher(), new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => true, 1000), _out, _example, _templates, () => DateTime.UnixEpoch);

        Result<SetupChangeResult> result = applier.Apply(existing, updated);

        Assert.True(result.IsSuccess);
        Assert.True(Config().Flag("http.localCertificate.enabled"));
    }

    private string Secret(string value)
    {
        string path = Path.Combine(_root, $"secret-{Guid.NewGuid():N}");
        File.WriteAllText(path, value + "\n");
        return "@" + path;
    }

    private string HaMcp => Path.Combine(_out, "config", "mcp", "ha.yaml");

    [Fact]
    public void TheHomeAssistantMcpFile_IsLeftAloneWhenTheAddressDidNotChange()
    {
        Install("--ha-url", "http://ha.lan:8123", "--secret", $"ha_token={Secret("t")}");
        File.WriteAllText(HaMcp, File.ReadAllText(HaMcp).Replace("http://ha.lan:8123", "http://ha-proxy.lan/api/mcp/assist", StringComparison.Ordinal));
        string edited = File.ReadAllText(HaMcp);

        SetupChangeResult result = Change(draft => draft.Language = "de");

        Assert.Equal(edited, File.ReadAllText(HaMcp));
        Assert.DoesNotContain(result.Changed, change => change.Contains("ha.yaml", StringComparison.Ordinal));
    }

    [Fact]
    public void ADeletedHomeAssistantMcpFile_IsNotRecreatedByAnUnrelatedChange()
    {
        Install("--ha-url", "http://ha.lan:8123", "--secret", $"ha_token={Secret("t")}");
        File.Delete(HaMcp);

        Change(draft => draft.Language = "de");

        Assert.False(File.Exists(HaMcp));
    }

    [Fact]
    public void ANewHomeAssistantAddress_IsWrittenToTheMcpFile()
    {
        Install("--ha-url", "http://ha.lan:8123", "--secret", $"ha_token={Secret("t")}");

        Change(draft => draft.HaUrl = "http://ha2.lan:8123");

        Assert.Contains("http://ha2.lan:8123/api/mcp/assist", File.ReadAllText(HaMcp), StringComparison.Ordinal);
    }

    [Fact]
    public void AnMcpServerInAnotherFileName_IsPatchedThere_NotWrittenAgainUnderItsId()
    {
        Install("--services", "mcp", "--mcp-id", "search", "--mcp-url", "http://s.lan/mcp");
        string mcp = Path.Combine(_out, "config", "mcp");
        File.Move(Path.Combine(mcp, "search.yaml"), Path.Combine(mcp, "search-server.yaml"));

        SetupChangeResult result = Change(draft => draft.Data("mcp").Items[0].Set("mcpUrl", "http://s2.lan/mcp"));

        Assert.False(File.Exists(Path.Combine(mcp, "search.yaml")));
        Assert.Contains("http://s2.lan/mcp", File.ReadAllText(Path.Combine(mcp, "search-server.yaml")), StringComparison.Ordinal);
        Assert.Contains(result.Changed, change => change.Contains("search-server.yaml", StringComparison.Ordinal));
    }

    [Fact]
    public void AnMcpServerInAnotherFileName_IsLeftAloneByARerunWithoutChanges()
    {
        Install("--services", "mcp", "--mcp-id", "search", "--mcp-url", "http://s.lan/mcp");
        string mcp = Path.Combine(_out, "config", "mcp");
        File.Move(Path.Combine(mcp, "search.yaml"), Path.Combine(mcp, "search-server.yaml"));

        SetupChangeResult result = Change(_ => { });

        Assert.True(result.NothingChanged);
        Assert.False(File.Exists(Path.Combine(mcp, "search.yaml")));
    }
}
