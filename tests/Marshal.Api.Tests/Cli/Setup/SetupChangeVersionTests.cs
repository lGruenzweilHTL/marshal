using Marshal.Abstractions;
using Marshal.Api.Cli.Setup;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>The version of the install: the template is the one of the version that wrote the file, whatever the image line says now.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class SetupChangeVersionTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private static readonly string _templates = Path.Combine(AppContext.BaseDirectory, "templates", "plugins");
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-version-").FullName;
    private readonly string _out;

    public SetupChangeVersionTests() => _out = Path.Combine(_root, "install");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Install(string version)
    {
        var terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(terminal, new StringReader(""), new InitEnvironment(_example, null, version, (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);
        int exit = command.Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna", "--host-gid", "1000", "--used-ports", "22"]);
        Assert.True(exit == 0, terminal.Output);
    }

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

    [Fact]
    public void TheReaderKnowsTheVersionThatWroteTheFile()
    {
        Install("1.2.3");
        string path = Path.Combine(_out, "compose.yaml");
        File.WriteAllText(path, File.ReadAllText(path).Replace("marshal:1.2.3", "marshal:1.2.4", StringComparison.Ordinal));

        ExistingInstall existing = SetupStateReader.Read(_out).Value;

        Assert.Equal("1.2.4", existing.ImageTag);
        Assert.Equal("1.2.3", existing.WrittenBy);
    }

    [Fact]
    public void AFileWrittenBy020AndUpdatedTo030_IsStillTheUneditedLayoutOf020()
    {
        Install("0.3.0");
        ExistingInstall fresh = SetupStateReader.Read(_out).Value;
        string path = Path.Combine(_out, "compose.yaml");
        // What the install was before update.sh changed the image line: the 0.2.0 layout, written by 0.2.0.
        SetupDraft draft = SetupStateReader.Read(_out).Value.Draft;
        File.WriteAllText(path, ComposeRenderer.Compose020(draft, "0.2.0").Replace("marshal:0.2.0", "marshal:0.3.0", StringComparison.Ordinal));
        Assert.Equal("0.3.0", fresh.ImageTag);

        SetupChangeResult result = Change(updated => updated.Secrets["extra_token"] = "t");

        Assert.Empty(result.NotApplied);
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
        string compose = File.ReadAllText(path);
        Assert.Contains("extra_token", compose, StringComparison.Ordinal);
        Assert.Contains("8080:8080", compose, StringComparison.Ordinal);
        Assert.Contains("for Marshal 0.2.0.", compose, StringComparison.Ordinal);
        Assert.Contains("marshal:0.3.0", compose, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAnswerTheOldLayoutCannotHold_IsNotApplied_AndSaysToUpdate()
    {
        Install("0.3.0");
        string path = Path.Combine(_out, "compose.yaml");
        SetupDraft draft = SetupStateReader.Read(_out).Value.Draft;
        File.WriteAllText(path, ComposeRenderer.Compose020(draft, "0.2.0").Replace("marshal:0.2.0", "marshal:0.3.0", StringComparison.Ordinal));
        string before = File.ReadAllText(path);

        SetupChangeResult result = Change(updated => updated.HttpPort = 8090);

        Assert.Equal(before, File.ReadAllText(path));
        Assert.Contains("./update.sh", Assert.Single(result.NotApplied), StringComparison.Ordinal);
    }

    [Fact]
    public void ARerunWithoutChanges_DoesNotUpgradeTheLayoutOfAnOlderFile()
    {
        Install("0.3.0");
        string path = Path.Combine(_out, "compose.yaml");
        SetupDraft draft = SetupStateReader.Read(_out).Value.Draft;
        File.WriteAllText(path, ComposeRenderer.Compose020(draft, "0.2.0").Replace("marshal:0.2.0", "marshal:0.3.0", StringComparison.Ordinal));
        string before = File.ReadAllText(path);

        SetupChangeResult result = Change(_ => { });

        Assert.True(result.NothingChanged);
        Assert.Equal(before, File.ReadAllText(path));
    }

    // A folder as 0.2.0 left it: its compose.yaml and marshal.yaml, and the example files of config/.
    private void Install020(bool editedCompose)
    {
        string golden = Path.Combine(AppContext.BaseDirectory, "Cli", "Setup", "Golden");
        Directory.CreateDirectory(Path.Combine(_out, "config"));
        string compose = File.ReadAllText(Path.Combine(golden, "compose-0.2.0.yaml"));
        File.WriteAllText(Path.Combine(_out, "compose.yaml"), editedCompose ? compose + "\n  extra:\n    image: busybox\n" : compose);
        File.Copy(Path.Combine(golden, "marshal-0.2.0.yaml"), Path.Combine(_out, "config", "marshal.yaml"));
        foreach (string path in Directory.EnumerateFiles(_example, "*", SearchOption.AllDirectories).Where(path => !path.EndsWith("marshal.yaml", StringComparison.Ordinal)))
        {
            string target = Path.Combine(_out, "config", Path.GetRelativePath(_example, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, overwrite: true);
        }
    }

    // What the wizard of this version answers for an install of 0.2.0: HTTPS of its own and a writable config.
    private SetupChangeResult Upgrade()
    {
        ExistingInstall existing = SetupStateReader.Read(_out).Value;
        SetupDraft updated = SetupStateReader.Read(_out).Value.Draft;
        updated.LocalCertificate = true;
        updated.HttpsPort = 8443;
        updated.LocalNames = ["box.lan", "10.0.0.35"];
        updated.HostGid = 1000;
        updated.ConfigEditor = true;
        var writer = new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => true, 1000);
        var applier = new SetupChange(new YamlTextPatcher(), writer, _out, _example, _templates, () => new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        Result<SetupChangeResult> result = applier.Apply(existing, updated, upgrade: true);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : "");
        return result.Value;
    }

    [Fact]
    public void An020Install_IsRecognized_AndItsUneditedComposeIsUpgraded()
    {
        Install020(editedCompose: false);

        SetupChangeResult result = Upgrade();

        Assert.Empty(result.NotApplied);
        string compose = File.ReadAllText(Path.Combine(_out, "compose.yaml"));
        Assert.Contains("image: ghcr.io/lgruenzweilhtl/marshal:0.2.0", compose, StringComparison.Ordinal);
        Assert.Contains("\"8443:8443\"", compose, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
        string config = File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml"));
        Assert.True(ConfigDocument.Parse(config)!.Flag("http.localCertificate.enabled"));
        Assert.Contains("ollama:11434", config, StringComparison.Ordinal);
    }

    [Fact]
    public void An020Install_WithAnEditedCompose_KeepsTheFile()
    {
        Install020(editedCompose: true);
        string edited = File.ReadAllText(Path.Combine(_out, "compose.yaml"));

        SetupChangeResult result = Upgrade();

        Assert.Equal(edited, File.ReadAllText(Path.Combine(_out, "compose.yaml")));
        Assert.Contains("\"8443:8443\"", File.ReadAllText(Path.Combine(_out, "compose.yaml.new")), StringComparison.Ordinal);
        Assert.NotEmpty(result.NotApplied);
    }

    private int Rerun(string version, out string output)
    {
        var terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(terminal, new StringReader(""), new InitEnvironment(_example, null, version, (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);
        int exit = command.Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna", "--host-gid", "1000", "--used-ports", "22", "--http-port", "8090"]);
        output = terminal.Output;
        return exit;
    }

    private Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(_out, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllText);

    [Fact]
    public void ANewerInstaller_ChangesNothing_AndSaysToRunTheUpdateFirst()
    {
        Install("1.2.3");
        Dictionary<string, string> before = Snapshot();

        int exit = Rerun("1.3.0", out string output);

        Assert.NotEqual(0, exit);
        Assert.Contains("./update.sh", output, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void AnOlderInstaller_ChangesNothing_AndSaysToUseTheMatchingOne()
    {
        Install("1.3.0");
        Dictionary<string, string> before = Snapshot();

        int exit = Rerun("1.2.3", out string output);

        Assert.NotEqual(0, exit);
        Assert.Contains("1.3.0", output, StringComparison.Ordinal);
        Assert.Contains("matching", output, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void TheVersionOfTheBuild_IsComparedWithoutItsMetadata()
    {
        Install("1.2.3");

        int exit = Rerun("1.2.3+abc123", out string output);

        Assert.True(exit == 0, output);
    }

    [Fact]
    public void LeavingTheDomain_LeavesTheCaddyfile_AndSaysItIsNotUsed()
    {
        InstallDomain();

        var terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(terminal, new StringReader(""), new InitEnvironment(_example, null, "1.2.3", (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);
        int exit = command.Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna", "--host-gid", "1000", "--used-ports", "22", "--reach", "lan"]);

        Assert.True(exit == 0, terminal.Output);
        Assert.True(File.Exists(Path.Combine(_out, "caddy", "Caddyfile")));
        Assert.Contains("Caddyfile is no longer used", terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("caddy:", File.ReadAllText(Path.Combine(_out, "compose.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void ReturningToTheSameDomain_WithTheOldCaddyfileStillThere_IsNotAnEditedFile()
    {
        InstallDomain();
        RunInit("--reach", "lan");

        int exit = RunInit("--reach", "domain", "--public-domain", "marshal.example.com");

        Assert.Equal(0, exit);
        Assert.False(File.Exists(Path.Combine(_out, "caddy", "Caddyfile.new")));
        Assert.Contains("caddy:", File.ReadAllText(Path.Combine(_out, "compose.yaml")), StringComparison.Ordinal);
    }

    private void InstallDomain() => Assert.Equal(0, RunInit("--reach", "domain", "--public-domain", "marshal.example.com"));

    private int RunInit(params string[] args)
    {
        var terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(terminal, new StringReader(""), new InitEnvironment(_example, null, "1.2.3", (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);
        int exit = command.Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna", "--host-gid", "1000", "--used-ports", "22", .. args]);
        Assert.True(exit == 0, terminal.Output);
        return exit;
    }

    [Fact]
    public void AReadOnlyCompose_StillTellsTheGroupOfConfig()
    {
        RunInit("--config-editor", "no");

        SetupDraft draft = SetupStateReader.Read(_out).Value.Draft;

        Assert.False(draft.ConfigEditor);
        Assert.Equal(1000, draft.HostGid);
    }

    [Fact]
    public void TurningTheEditorOn_OfAReadOnlyInstall_IsAnUneditedComposeAndSharesTheTree()
    {
        RunInit("--config-editor", "no");

        int exit = RunInit("--config-editor", "yes");

        Assert.Equal(0, exit);
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
        Assert.Contains("./config:/config:rw", File.ReadAllText(Path.Combine(_out, "compose.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheGroupCannotBeSet_TheEditorIsReportedNotApplied_WithTheCommand()
    {
        RunInit("--config-editor", "no");
        ExistingInstall existing = SetupStateReader.Read(_out).Value;
        SetupDraft updated = SetupStateReader.Read(_out).Value.Draft;
        updated.ConfigEditor = true;
        var writer = new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => false, 1000);
        var applier = new SetupChange(new YamlTextPatcher(), writer, _out, _example, _templates, () => DateTime.UnixEpoch);

        SetupChangeResult result = applier.Apply(existing, updated).Value;

        string problem = Assert.Single(result.NotApplied, text => text.Contains("config editor cannot save", StringComparison.Ordinal));
        Assert.Contains("sudo chown -R :1000", problem, StringComparison.Ordinal);
        Assert.Contains("chmod -R g+w", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void ChangingTheGroup_WithTheEditorOn_SharesTheTreeAgain()
    {
        RunInit();
        var chowned = new List<string>();
        ExistingInstall existing = SetupStateReader.Read(_out).Value;
        SetupDraft updated = SetupStateReader.Read(_out).Value.Draft;
        updated.HostGid = 2000;
        var writer = new FileSetupWriter(_out, null, ImageUser.Fallback, (path, _, gid) => { chowned.Add($"{path}:{gid}"); return true; }, 2000);
        var applier = new SetupChange(new YamlTextPatcher(), writer, _out, _example, _templates, () => DateTime.UnixEpoch);

        SetupChangeResult result = applier.Apply(existing, updated).Value;

        Assert.Empty(result.NotApplied);
        Assert.Contains($"{Path.Combine(_out, "config", "marshal.yaml")}:2000", chowned);
    }
}
