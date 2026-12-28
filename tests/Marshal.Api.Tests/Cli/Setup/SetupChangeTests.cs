using Marshal.Abstractions;
using Marshal.Api.Cli.Setup;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>Running <c>marshal init</c> again in an installed folder: defaults from the install, only changed keys, secrets kept.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class SetupChangeTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private static readonly string[] _host = ["--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna"];

    // The ports Marshal itself publishes are in use on the host while it runs.
    private static readonly string[] _running = ["--used-ports", "8080,8443,22"];

    private readonly string _root = Directory.CreateTempSubdirectory("marshal-change-").FullName;
    private readonly string _out;
    private FakeTerminal _terminal = new() { IsInteractive = false };

    public SetupChangeTests() => _out = Path.Combine(_root, "install");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private int Rerun(params string[] args) => Run([.. args.Contains("--used-ports") ? [] : _running, .. args]);

    private int Run(params string[] args) => Command(["--out", _out, "--non-interactive", .. _host, .. args]);

    private int Command(string[] args)
    {
        _terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(
            _terminal,
            new StringReader(""),
            new InitEnvironment(_example, null, "1.2.3", (_, _, _) => true, ImageUser.Fallback, Path.Combine(AppContext.BaseDirectory, "templates", "plugins")),
            SetupProbes.None);
        return command.Run(args);
    }

    private string Secret(string name, string value)
    {
        string path = Path.Combine(_root, $"{name}.txt");
        File.WriteAllText(path, value + "\n");
        return "@" + path;
    }

    private Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(_out, "*", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}backups{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(path => Path.GetRelativePath(_out, path), File.ReadAllText);

    private string File_(string relative) => File.ReadAllText(Path.Combine(_out, relative));

    private void Install(params string[] args) => Assert.True(Run(args) == 0, _terminal.Output);

    [Fact]
    public void Rerun_WithoutChanges_SaysSoAndWritesNothing()
    {
        Install("--services", "searxng", "--searxng-url", "http://searx.lan:8080");
        Dictionary<string, string> before = Snapshot();

        int exit = Rerun("--services", "searxng", "--searxng-url", "http://searx.lan:8080");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Contains("Nothing changed", _terminal.Output, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
        Assert.False(Directory.Exists(Path.Combine(_out, "backups")));
    }

    [Fact]
    public void Rerun_WithNoAnswersAtAll_KeepsTheServicesOfTheInstall()
    {
        Install("--services", "searxng,freshrss", "--searxng-url", "http://searx.lan:8080", "--freshrss-url", "http://rss.lan", "--freshrss-user", "me", "--secret", $"freshrss_api={Secret("rss", "pw")}");
        Dictionary<string, string> before = Snapshot();

        int exit = Rerun();

        Assert.True(exit == 0, _terminal.Output);
        Assert.Equal(before, Snapshot());
        Assert.Contains("Nothing changed", _terminal.Output, StringComparison.Ordinal);
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rerun_OrUpgrade_KeepsAHandWrittenTokenName(bool upgrade)
    {
        Install("--services", "searxng", "--searxng-url", "http://searx.lan:8080");
        Directory.CreateDirectory(Path.Combine(_out, "config", "mcp"));
        const string Server = "id: search\ntransport: http\nurl: http://search.lan/mcp\nauthTokenSecret: search_token\nuntrusted: true\n";
        File.WriteAllText(Path.Combine(_out, "config", "mcp", "search.yaml"), Server);

        // --upgrade is what update.sh runs: it takes no answers.
        int exit = upgrade ? Command(["--upgrade", "--out", _out, .. _host, .. _running]) : Rerun("--services", "searxng,mcp", "--searxng-url", "http://searx2.lan:8080");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Equal(Server, File_("config/mcp/search.yaml"));
    }

    public static TheoryData<string, string[]> Installs => new()
    {
        { "lan", [] },
        { "anthropic with home assistant", ["--provider", "anthropic", "--secret", "anthropic_key=@KEY", "--ha-url", "http://ha.lan:8123", "--secret", "ha_token=@KEY"] },
        { "openai-compatible", ["--provider", "openai-compatible", "--model-endpoint", "http://llama:8080/v1", "--secret", "openai_key=@KEY"] },
        { "another ollama", ["--model-endpoint", "http://10.0.0.9:11434"] },
        { "domain", ["--reach", "domain", "--public-domain", "marshal.example.com"] },
        { "proxy on the host", ["--reach", "proxy", "--public-domain", "marshal.example.com", "--proxy-location", "host"] },
        { "proxy in a container", ["--reach", "proxy", "--public-domain", "marshal.example.com", "--proxy-location", "container", "--proxy-network", "proxy", "--networks", "proxy=172.20.0.0/16"] },
        { "proxy on another machine", ["--reach", "proxy", "--public-domain", "https://m.example.com/marshal/", "--proxy-location", "machine", "--proxy-address", "172.18.0.0/16,10.0.0.5"] },
        { "editor off", ["--config-editor", "no"] },
        { "another http port", ["--http-port", "8090"] },
        { "demo", ["--demo", "yes"] },
        { "services", ["--services", "printers,searxng,freshrss,caldav,notes,seerr,sonarr,radarr,jellyfin,github,proxmox,mcp,plugin", "--printer-name", "voron", "--printer-url", "http://voron.lan:7125", "--searxng-url", "http://searx.lan:8080", "--freshrss-url", "http://rss.lan", "--freshrss-user", "me", "--caldav-account", "home", "--caldav-url", "https://cloud.example.org/dav/", "--caldav-user", "me", "--notes-remote", "https://git.example.com/me/notes.git", "--seerr-url", "http://seerr.lan", "--sonarr-url", "http://sonarr.lan", "--radarr-url", "http://radarr.lan", "--jellyfin-url", "http://jf.lan:8096", "--github-repo", "me/homelab", "--github-id", "homelab", "--proxmox-url", "https://pve.lan:8006/", "--proxmox-token-id", "marshal@pve!marshal", "--mcp-id", "search", "--mcp-url", "http://search.lan/mcp", "--secret", "freshrss_api=@KEY", "--secret", "caldav_home=@KEY", "--secret", "seerr_api_key=@KEY", "--secret", "sonarr_api_key=@KEY", "--secret", "radarr_api_key=@KEY", "--secret", "github_pat=@KEY", "--secret", "proxmox_token=@KEY", "--secret", "mcp_search=@KEY"] },
        { "sso", ["--reach", "domain", "--public-domain", "marshal.example.com", "--services", "sso", "--oidc-authority", "https://auth.example.com/", "--secret", "oidc_client=@KEY"] },
    };

    [Theory]
    [MemberData(nameof(Installs))]
    public void Rerun_OfAnyInstall_WithoutAnswers_ChangesNothing(string path, string[] arguments)
    {
        string key = Secret("shared", "value-of-the-secret");
        string[] install = [.. arguments.Select(argument => argument.Replace("@KEY", key, StringComparison.Ordinal))];
        bool domain = arguments.Contains("domain") || arguments.Contains("--public-domain");
        Assert.True(Run(install) == 0, $"{path}: {_terminal.Output}");
        Dictionary<string, string> before = Snapshot();

        int exit = Rerun("--used-ports", domain ? "80,443,8080,8090,8443,22" : "8080,8090,8443,22");

        Assert.True(exit == 0, $"{path}: {_terminal.Output}");
        Assert.Contains("Nothing changed", _terminal.Output, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
    }

    // What the web UI's config editor allows: more keys in every entry and mapping the installer wrote, other limits, other keys.
    private void TuneInTheWebUi()
    {
        string path = Path.Combine(_out, "config", "marshal.yaml");
        string text = File.ReadAllText(path);
        SetupDraft draft = SetupStateReader.Read(_out).Value.Draft;
        var mappings = new HashSet<string>(StringComparer.Ordinal);
        var operations = new List<YamlPatchOperation>();
        void Walk(string at, object? value)
        {
            if (value is IDictionary<string, object?> map)
            {
                mappings.Add(at);
                foreach ((string key, object? child) in map)
                    Walk($"{at}.{YamlPath.Escape(key)}", child);
            }
            else if (value is System.Collections.IList items && value is not string)
            {
                for (int i = 0; i < items.Count; i++)
                    Walk($"{at}[{i}]", items[i]);
            }
        }

        foreach (YamlPatchOperation operation in SetupRenderer.ConfigOperations(draft))
        {
            if (operation is YamlSetOperation set)
            {
                Walk(set.Path, ConfigValues.Plain(set.Value));
                if (set.Path.EndsWith(".contextLength", StringComparison.Ordinal))
                    operations.Add(new YamlSetOperation(set.Path, 12345));
            }
            else if (operation is YamlAppendOperation append && ConfigValues.Plain(append.Value) is IDictionary<string, object?> entry && ConfigDocument.Parse(text)!.Items(append.Path).Select((item, index) => (item, index)).FirstOrDefault(pair => pair.item.Text("name") == entry["name"]?.ToString()) is { item: not null } found)
            {
                Walk($"{append.Path}[{found.index}]", entry);
            }
        }

        // The mappings that list things (accounts, repositories) get their entries tuned, not a new entry.
        mappings.ExceptWith(["calendar.caldav.accounts", "github.repos"]);
        operations.AddRange(mappings.Where(mapping => ConfigDocument.Parse(text)!.Has(mapping)).Order(StringComparer.Ordinal).Select(mapping => new YamlAddOperation(mapping, "zzTuned", "yes")));
        operations.Add(new YamlAddOperation("", "zzOperatorOwn", new Dictionary<string, object?> { ["a"] = "1" }));
        Result<string> tuned = new YamlTextPatcher().Apply(text, operations);
        Assert.True(tuned.IsSuccess, tuned.IsFailure ? tuned.Error.Message : "");
        File.WriteAllText(path, tuned.Value + "# added in the web UI\n");
    }

    [Theory]
    [MemberData(nameof(Installs))]
    public void Rerun_AfterTheWebUiTunedTheConfig_ChangesNothing(string path, string[] arguments)
    {
        string key = Secret("shared", "value-of-the-secret");
        string[] install = [.. arguments.Select(argument => argument.Replace("@KEY", key, StringComparison.Ordinal))];
        bool domain = arguments.Contains("domain") || arguments.Contains("--public-domain");
        Assert.True(Run(install) == 0, $"{path}: {_terminal.Output}");
        string original = File_("config/marshal.yaml");
        TuneInTheWebUi();
        Assert.NotEqual(original, File_("config/marshal.yaml"));
        Dictionary<string, string> before = Snapshot();

        int exit = Rerun("--used-ports", domain ? "80,443,8080,8090,8443,22" : "8080,8090,8443,22");

        Assert.True(exit == 0, $"{path}: {_terminal.Output}");
        Assert.Contains("Nothing changed", _terminal.Output, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Rerun_WithAnEditedComposeAndCaddyfile_ChangesNothingAndWritesNoProposal()
    {
        Assert.True(Run("--reach", "domain", "--public-domain", "marshal.example.com") == 0, _terminal.Output);
        File.AppendAllText(Path.Combine(_out, "compose.yaml"), "\n# mine\n");
        File.AppendAllText(Path.Combine(_out, "caddy", "Caddyfile"), "\n# mine\n");
        Dictionary<string, string> before = Snapshot();

        int exit = Rerun("--used-ports", "80,443,8080,22");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Contains("Nothing changed", _terminal.Output, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Reader_TurnsTheFilesBackIntoTheAnswers_SecretsIncluded_AndNotesWhatIsNotAService()
    {
        string key = Secret("shared", "value-of-the-secret");
        string[] services = [.. Installs.Single(entry => entry.Data.Item1 == "services").Data.Item2.Select(argument => argument.Replace("@KEY", key, StringComparison.Ordinal))];
        Install([.. services, "--used-ports", "22"]);

        Marshal.Abstractions.Result<ExistingInstall> read = SetupStateReader.Read(_out);

        Assert.True(read.IsSuccess);
        SetupDraft draft = read.Value.Draft;
        Assert.Equal(["printers", "searxng", "freshrss", "caldav", "notes", "seerr", "sonarr", "radarr", "jellyfin", "github", "proxmox", "mcp", "plugin"], draft.Services);
        Assert.Equal("voron", draft.Data("printers").Items.Single().Get("printerName"));
        Assert.Equal("homelab", draft.Data("github").Items.Single().Get("githubId"));
        Assert.Equal("value-of-the-secret", draft.Secrets["github_pat"]);
        Assert.Equal("lan", draft.Reach);
        Assert.Equal("1.2.3", read.Value.ImageTag);
        Assert.True(draft.FromInstall);
        Assert.Equal(8080, draft.HttpPort);
        Assert.Equal(8443, draft.HttpsPort);
    }

    [Fact]
    public void Interactive_PressingEnterThroughEveryQuestion_ChangesNothing()
    {
        Install("--services", "searxng", "--searxng-url", "http://searx.lan:8080");
        Dictionary<string, string> before = Snapshot();
        _terminal = new FakeTerminal { IsInteractive = false };
        _terminal.Type([.. Enumerable.Repeat("", 40)]);
        var command = new InitCommand(
            _terminal,
            new StringReader(""),
            new InitEnvironment(_example, null, "1.2.3", (_, _, _) => true, ImageUser.Fallback, Path.Combine(AppContext.BaseDirectory, "templates", "plugins")),
            SetupProbes.None);

        int exit = command.Run(["--out", _out, .. _host, .. _running]);

        Assert.True(exit == 0, _terminal.Output);
        Assert.Contains("Found a Marshal 1.2.3 install", _terminal.Output, StringComparison.Ordinal);
        Assert.Contains("Nothing changed", _terminal.Output, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void OneSettingChanged_OnlyThatKeyChanges_AndTheOldFilesAreBackedUp()
    {
        Install();
        string oldMain = File_("config/marshal.yaml");
        string oldCompose = File_("compose.yaml");

        int exit = Rerun("--standard-model", "qwen3:14b");

        Assert.True(exit == 0, _terminal.Output);
        string newMain = File_("config/marshal.yaml");
        Assert.Contains("model: \"qwen3:14b\"", newMain, StringComparison.Ordinal);
        string[] changedLines = [.. newMain.Split('\n').Zip(oldMain.Split('\n')).Where(pair => pair.First != pair.Second).Select(pair => pair.First)];
        Assert.Single(changedLines);
        Assert.Equal(oldCompose, File_("compose.yaml"));
        string backup = Assert.Single(Directory.GetDirectories(Path.Combine(_out, "backups")));
        Assert.Equal(oldMain, File.ReadAllText(Path.Combine(backup, "config", "marshal.yaml")));
        Assert.Equal(oldCompose, File.ReadAllText(Path.Combine(backup, "compose.yaml")));
        Assert.Matches(@"^\d{8}-\d{6}$", Path.GetFileName(backup));
        Assert.Contains("ollama pull qwen3:14b", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void EditsOfTheOperatorInTheConfig_Stay()
    {
        Install();
        string path = Path.Combine(_out, "config", "marshal.yaml");
        File.WriteAllText(path, "# my own note\n" + File.ReadAllText(path).Replace("redactTools: []", "redactTools: [\"mail.*\"]", StringComparison.Ordinal));

        int exit = Rerun("--standard-model", "qwen3:14b");

        Assert.True(exit == 0, _terminal.Output);
        string main = File_("config/marshal.yaml");
        Assert.Contains("# my own note", main, StringComparison.Ordinal);
        Assert.Contains("redactTools: [\"mail.*\"]", main, StringComparison.Ordinal);
    }

    [Fact]
    public void Secrets_AreKeptWithoutBeingGivenAgain_AndNeverPrinted()
    {
        Install("--provider", "anthropic", "--secret", $"anthropic_key={Secret("key", "sk-ant-keep-me")}");

        int exit = Rerun("--standard-model", "claude-sonnet-5-5");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Equal("sk-ant-keep-me", File_("secrets/anthropic_key").TrimEnd('\n'));
        Assert.DoesNotContain("sk-ant-keep-me", _terminal.Output, StringComparison.Ordinal);
        Assert.Contains("claude-sonnet-5-5", File_("config/marshal.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void ASecretGivenAgain_ReplacesTheOldOne()
    {
        Install("--provider", "anthropic", "--secret", $"anthropic_key={Secret("key", "sk-ant-old")}");

        int exit = Rerun("--secret", $"anthropic_key={Secret("key2", "sk-ant-new")}");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Equal("sk-ant-new", File_("secrets/anthropic_key").TrimEnd('\n'));
        Assert.Contains("secrets/anthropic_key", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnPorts_AreNotInUse_SoTheyAreKept()
    {
        Install();

        // 8080 and 8443 are in --used-ports (this install holds them): the answers are still 8080 and 8443.
        Assert.True(Rerun() == 0, _terminal.Output);

        Assert.Contains("\"8080:8080\"", File_("compose.yaml"), StringComparison.Ordinal);
        Assert.Contains("\"8443:8443\"", File_("compose.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void AnotherPort_ReplacesAnUneditedCompose()
    {
        Install();

        int exit = Rerun("--http-port", "8081");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Contains("\"8081:8080\"", File_("compose.yaml"), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
        Assert.Contains("\"8080:8080\"", File.ReadAllText(Path.Combine(Assert.Single(Directory.GetDirectories(Path.Combine(_out, "backups"))), "compose.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void EditedCompose_IsNeverOverwritten_TheNewOneIsNextToIt_AndTheOutcomeIsNotSuccess()
    {
        Install();
        File.AppendAllText(Path.Combine(_out, "compose.yaml"), "\n# my service\n  extra:\n    image: busybox\n");
        string edited = File_("compose.yaml");

        int exit = Rerun("--http-port", "8081");

        Assert.Equal(3, exit);
        Assert.Equal(edited, File_("compose.yaml"));
        Assert.Contains("\"8081:8080\"", File_("compose.yaml.new"), StringComparison.Ordinal);
        Assert.Contains("compose.yaml was edited", _terminal.Output, StringComparison.Ordinal);
        Assert.Contains("+       - \"8081:8080\"", _terminal.Output, StringComparison.Ordinal);
        Assert.Contains("-       - \"8080:8080\"", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("The settings are changed.", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void EditedCompose_IsLeftAlone_WhenTheAnswersDoNotChangeIt()
    {
        Install();
        File.AppendAllText(Path.Combine(_out, "compose.yaml"), "\n# my service\n  extra:\n    image: busybox\n");
        string edited = File_("compose.yaml");

        int exit = Rerun("--standard-model", "qwen3:14b");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Equal(edited, File_("compose.yaml"));
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
    }

    [Fact]
    public void ThePinnedSubnet_IsKept()
    {
        Install("--reach", "domain", "--public-domain", "marshal.example.com", "--network-subnet", "172.30.5.0/24");
        string compose = File_("compose.yaml");

        // The host facts of the rerun name another subnet; the install keeps its own.
        int exit = Rerun("--used-ports", "80,443,8080,22", "--network-subnet", "172.31.9.0/24");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Equal(compose, File_("compose.yaml"));
        Assert.Contains("172.30.5.0/24", File_("compose.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void AServiceAddedLater_IsAddedAndTheRestStays()
    {
        Install("--services", "searxng", "--searxng-url", "http://searx.lan:8080");

        int exit = Rerun("--services", "searxng,mcp", "--mcp-id", "search", "--mcp-url", "http://search.lan/mcp");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Contains("url: \"http://search.lan/mcp\"", File_("config/mcp/search.yaml"), StringComparison.Ordinal);
        Assert.Contains("http://searx.lan:8080", File_("config/marshal.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void AServiceTurnedOff_IsRemovedFromTheConfig()
    {
        Install("--services", "searxng", "--searxng-url", "http://searx.lan:8080");

        int exit = Rerun("--services", "none");

        Assert.True(exit == 0, _terminal.Output);
        Assert.DoesNotContain("http://searx.lan:8080", File_("config/marshal.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnswerTheInstallerCannotApply_IsReported_NotCalledSuccess()
    {
        Install("--services", "plugin");

        int exit = Rerun("--services", "none");

        Assert.Equal(3, exit);
        Assert.Contains("Plugin quickstart", _terminal.Output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_out, "config", "plugins", "example", "plugin.yaml")));
        Assert.DoesNotContain("The settings are changed.", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void FolderWithoutAnInstall_IsStillAFreshInstall()
    {
        Directory.CreateDirectory(_out);
        File.WriteAllText(Path.Combine(_out, "compose.yaml"), "services:\n  other:\n    image: nginx\n");

        Run();

        Assert.Equal("services:\n  other:\n    image: nginx\n", File_("compose.yaml"));
        Assert.DoesNotContain("Found a Marshal", _terminal.Output, StringComparison.Ordinal);
    }
}
