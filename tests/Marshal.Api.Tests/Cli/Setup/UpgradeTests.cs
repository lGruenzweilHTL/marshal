using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>
/// <c>marshal init --upgrade</c> (design D13) from the files of a real 0.2.0 install (<c>Golden/</c>, written by the 0.2.0 image):
/// a LAN install gets HTTPS of its own, an install behind a proxy keeps its trust settings, an edited <c>compose.yaml</c> is never
/// overwritten and never promised an HTTPS link, and a second run changes nothing.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class UpgradeTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private static readonly string _templates = Path.Combine(AppContext.BaseDirectory, "templates", "plugins");
    private static readonly string _golden = Path.Combine(AppContext.BaseDirectory, "Cli", "Setup", "Golden");
    private static readonly string[] _host = ["--host-address", "10.0.0.35", "--host-name", "box", "--host-gid", "1000", "--used-ports", "22,8080"];
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-upgrade-").FullName;
    private readonly string _out;

    public UpgradeTests() => _out = Path.Combine(_root, "install");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // A folder as 0.2.0 left it. update.sh has changed the image line already when the upgrade runs, as it does in the real call order.
    private void Install020(string marshalYaml = "marshal-0.2.0.yaml", string? compose = null, string tag = "0.3.0")
    {
        Directory.CreateDirectory(Path.Combine(_out, "config"));
        string text = compose ?? File.ReadAllText(Path.Combine(_golden, "compose-0.2.0.yaml"));
        File.WriteAllText(Path.Combine(_out, "compose.yaml"), text.Replace("marshal:0.2.0", $"marshal:{tag}", StringComparison.Ordinal));
        File.Copy(Path.Combine(_golden, marshalYaml), Path.Combine(_out, "config", "marshal.yaml"));
        foreach (string path in Directory.EnumerateFiles(_example, "*", SearchOption.AllDirectories).Where(path => !path.EndsWith("marshal.yaml", StringComparison.Ordinal)))
        {
            string target = Path.Combine(_out, "config", Path.GetRelativePath(_example, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, overwrite: true);
        }
    }

    private int Upgrade(out string output, string version = "0.3.0", params string[] extra)
    {
        var terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(terminal, new StringReader(""), new InitEnvironment(_example, null, version, (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);
        int exit = command.Run(["--upgrade", "--out", _out, "--result", Path.Combine(_root, "result"), .. _host, .. extra]);
        output = terminal.Output;
        return exit;
    }

    private Dictionary<string, string> Result() =>
        File.ReadAllLines(Path.Combine(_root, "result")).Where(line => line.Contains('=', StringComparison.Ordinal)).GroupBy(line => line[..line.IndexOf('=', StringComparison.Ordinal)])
            .ToDictionary(group => group.Key, group => string.Join("|", group.Select(line => line[(line.IndexOf('=', StringComparison.Ordinal) + 1)..])));

    private Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(_out, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllText);

    private string Read(string relative) => File.ReadAllText(Path.Combine(_out, relative));

    [Fact]
    public void ALanInstall_GetsHttpsOfItsOwn_AndTheLinkIsReported()
    {
        Install020();

        int exit = Upgrade(out string output);

        Assert.True(exit == 0, output);
        string compose = Read("compose.yaml");
        Assert.Contains("\"8080:8080\"", compose, StringComparison.Ordinal);
        Assert.Contains("\"8443:8443\"", compose, StringComparison.Ordinal);
        Assert.Contains("max-size", compose, StringComparison.Ordinal);
        Assert.Contains("for Marshal 0.3.0.", compose, StringComparison.Ordinal);
        Assert.Contains("image: ghcr.io/lgruenzweilhtl/marshal:0.3.0", compose, StringComparison.Ordinal);
        ConfigDocument config = ConfigDocument.Parse(Read("config/marshal.yaml"))!;
        Assert.True(config.Flag("http.localCertificate.enabled"));
        Assert.Equal(["10.0.0.35", "box", "localhost"], config.List("http.localCertificate.names"));
        Assert.Equal("https://10.0.0.35:8443/", config.Text("notifications.publicUrl"));
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
        Dictionary<string, string> result = Result();
        Assert.Equal("upgraded", result["layout"]);
        Assert.Equal("on", result["https"]);
        Assert.Equal("8443", result["https_port"]);
        Assert.Equal("https://10.0.0.35:8443/|https://localhost:8443/", result["link"]);
        Assert.Equal("http://10.0.0.35:8080", result["token_url"]);
    }

    [Fact]
    public void AnInstallWithSecrets_IsNotEdited_AndKeepsItsSecrets()
    {
        Install020("marshal-0.2.0-secrets.yaml", File.ReadAllText(Path.Combine(_golden, "compose-0.2.0-secrets.yaml")));
        Directory.CreateDirectory(Path.Combine(_out, "secrets"));
        File.WriteAllText(Path.Combine(_out, "secrets", "anthropic_key"), "dummy-anthropic");
        File.WriteAllText(Path.Combine(_out, "secrets", "ha_token"), "dummy-ha");

        int exit = Upgrade(out string output);

        Assert.True(exit == 0, output);
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
        Assert.Contains("\"8443:8443\"", Read("compose.yaml"), StringComparison.Ordinal);
        Assert.Contains("file: ./secrets/ha_token", Read("compose.yaml"), StringComparison.Ordinal);
        Assert.Contains("file: ./secrets/anthropic_key", Read("compose.yaml"), StringComparison.Ordinal);
        Assert.Equal("dummy-ha", Read("secrets/ha_token"));
    }

    [Fact]
    public void TheConfigFolderStaysReadOnly_AndOtherKeysAreUntouched()
    {
        Install020();
        string before = Read("config/marshal.yaml");

        Upgrade(out _);

        Assert.Contains("./config:/config:ro", Read("compose.yaml"), StringComparison.Ordinal);
        Assert.DoesNotContain("\n    group_add:", Read("compose.yaml"), StringComparison.Ordinal);
        string[] added = [.. Read("config/marshal.yaml").Split('\n').Except(before.Split('\n'))];
        Assert.All(added, line => Assert.True(line.Contains("localCertificate", StringComparison.Ordinal) || line.Contains("publicUrl", StringComparison.Ordinal)
            || line.Contains("enabled", StringComparison.Ordinal) || line.Contains("names", StringComparison.Ordinal) || line.Contains("port", StringComparison.Ordinal)
            || line.Contains("10.0.0.35", StringComparison.Ordinal) || line.Contains("box", StringComparison.Ordinal) || line.Contains("localhost", StringComparison.Ordinal) || line.Contains("http", StringComparison.Ordinal), line));
        Assert.DoesNotContain(Directory.EnumerateDirectories(_out), path => path.EndsWith("backups", StringComparison.Ordinal));
    }

    [Fact]
    public void ASecondRun_ChangesNothing()
    {
        Install020();
        Upgrade(out _);
        Dictionary<string, string> before = Snapshot();

        int exit = Upgrade(out string output);

        Assert.True(exit == 0, output);
        Assert.Equal(before, Snapshot());
        Dictionary<string, string> result = Result();
        Assert.Equal("current", result["layout"]);
        Assert.Equal("on", result["https"]);
        Assert.Equal("https://10.0.0.35:8443/|https://localhost:8443/", result["link"]);
    }

    [Fact]
    public void AfterTheUpgrade_ANormalRerun_DoesNotCallTheComposeEdited()
    {
        Install020();
        Upgrade(out _);
        var terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(terminal, new StringReader(""), new InitEnvironment(_example, null, "0.3.0", (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);

        int exit = command.Run(["--out", _out, "--non-interactive", .. _host, "--used-ports", "22", "--host-timezone", "Europe/Vienna"]);

        Assert.True(exit == 0, terminal.Output);
        Assert.DoesNotContain("edited", terminal.Output, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
    }

    [Fact]
    public void AnInstallBehindAProxy_KeepsItsTrustSettings_AndGetsNoPort8443()
    {
        Install020("marshal-0.2.0-proxy.yaml");
        string config = Read("config/marshal.yaml");

        int exit = Upgrade(out string output);

        Assert.True(exit == 0, output);
        Assert.Equal(config, Read("config/marshal.yaml"));
        string compose = Read("compose.yaml");
        Assert.DoesNotContain("8443", compose, StringComparison.Ordinal);
        Assert.Contains("max-size", compose, StringComparison.Ordinal);
        Assert.Contains("for Marshal 0.3.0.", compose, StringComparison.Ordinal);
        Dictionary<string, string> result = Result();
        Assert.Equal("upgraded", result["layout"]);
        Assert.Equal("no", result["https"]);
        Assert.Equal("proxy", result["reach"]);
        Assert.Equal("https://marshal.example.com/", result["link"]);
        Assert.False(result.ContainsKey("https_port"));
    }

    [Fact]
    public void AProxyInstall_SecondRun_ChangesNothing()
    {
        Install020("marshal-0.2.0-proxy.yaml");
        Upgrade(out _);
        Dictionary<string, string> before = Snapshot();

        Assert.Equal(0, Upgrade(out _));

        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void AnEditedCompose_IsKept_TheNewOneIsNextToIt_AndNoHttpsIsPromised()
    {
        Install020(compose: File.ReadAllText(Path.Combine(_golden, "compose-0.2.0.yaml")) + "\n  extra:\n    image: busybox\n");
        Dictionary<string, string> before = Snapshot();

        int exit = Upgrade(out string output);

        Assert.Equal(3, exit);
        Assert.Equal(before[Path.Combine(_out, "compose.yaml")], Read("compose.yaml"));
        Assert.Equal(before[Path.Combine(_out, "config", "marshal.yaml")], Read("config/marshal.yaml"));
        string proposal = Read("compose.yaml.new");
        Assert.Contains("\"8443:8443\"", proposal, StringComparison.Ordinal);
        Assert.Contains("compose.yaml.new", output, StringComparison.Ordinal);
        Assert.Contains("edited", output, StringComparison.Ordinal);
        Assert.Contains("http.localCertificate", output, StringComparison.Ordinal);
        Dictionary<string, string> result = Result();
        Assert.Equal("edited", result["layout"]);
        Assert.Equal("edited", result["https"]);
        Assert.False(result.ContainsKey("https_port"));
        Assert.DoesNotContain("8443", result.GetValueOrDefault("link", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void AnEditedCompose_SecondRun_ChangesNothingMore()
    {
        Install020(compose: File.ReadAllText(Path.Combine(_golden, "compose-0.2.0.yaml")) + "\n  extra:\n    image: busybox\n");
        Upgrade(out _);
        Dictionary<string, string> before = Snapshot();

        Assert.Equal(3, Upgrade(out _));

        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void WhenPort8443IsTaken_TheUpdateGoesOn_WithoutHttps_AndSaysSo()
    {
        Install020();
        string config = Read("config/marshal.yaml");

        int exit = Upgrade(out string output, "0.3.0", "--used-ports", "22,8080,8443");

        Assert.Equal(3, exit);
        Assert.Contains("8443", output, StringComparison.Ordinal);
        Assert.Equal(config, Read("config/marshal.yaml"));
        string compose = Read("compose.yaml");
        Assert.DoesNotContain("8443", compose, StringComparison.Ordinal);
        Assert.Contains("for Marshal 0.3.0.", compose, StringComparison.Ordinal);
        Dictionary<string, string> result = Result();
        Assert.Equal("port", result["https"]);
        Assert.False(result.ContainsKey("https_port"));
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml.new")));
    }

    [Fact]
    public void AnInstallThatDeclinedHttpsEarlier_IsNotGivenItLater()
    {
        Install020();
        Upgrade(out _, "0.3.0", "--used-ports", "22,8080,8443");
        Dictionary<string, string> before = Snapshot();

        int exit = Upgrade(out string output);

        Assert.True(exit == 0, output);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void APublicUrlOnAnAddress_WithoutProxies_IsALanInstall()
    {
        Install020("marshal-0.2.0.yaml");
        string path = Path.Combine(_out, "config", "marshal.yaml");
        File.WriteAllText(path, File.ReadAllText(path).Replace("  quietHoursMode: hold", "  publicUrl: http://10.0.0.35:8080/\n  quietHoursMode: hold", StringComparison.Ordinal));

        int exit = Upgrade(out string output);

        Assert.True(exit == 0, output);
        Assert.Equal("https://10.0.0.35:8443/", ConfigDocument.Parse(Read("config/marshal.yaml"))!.Text("notifications.publicUrl"));
        Assert.Equal("on", Result()["https"]);
    }

    [Fact]
    public void WithoutALanAddress_TheCertificateCoversTheHostName()
    {
        Install020();

        int exit = Upgrade(out string output, "0.3.0", "--host-address", "");

        Assert.True(exit == 0, output);
        ConfigDocument config = ConfigDocument.Parse(Read("config/marshal.yaml"))!;
        Assert.Equal(["box", "localhost"], config.List("http.localCertificate.names"));
    }

    [Fact]
    public void WithTheImageLineStillOnTheOldVersion_TheUpgradeAlsoWorks()
    {
        Install020(tag: "0.2.0");

        int exit = Upgrade(out string output);

        Assert.True(exit == 0, output);
        Assert.Contains("image: ghcr.io/lgruenzweilhtl/marshal:0.2.0", Read("compose.yaml"), StringComparison.Ordinal);
        Assert.Contains("for Marshal 0.3.0.", Read("compose.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void AnInstallNewerThanTheInstaller_IsLeftAlone()
    {
        Install020(tag: "0.4.0");
        Dictionary<string, string> before = Snapshot();

        int exit = Upgrade(out string output);

        Assert.Equal(1, exit);
        Assert.Contains("0.4.0", output, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void AFolderWithoutAnInstall_IsAnError()
    {
        Directory.CreateDirectory(_out);

        int exit = Upgrade(out string output);

        Assert.Equal(1, exit);
        Assert.Contains("no Marshal install", output, StringComparison.Ordinal);
    }

    [Fact]
    public void UpgradeTakesNoAnswers()
    {
        Install020();

        int exit = Upgrade(out string output, "0.3.0", "--non-interactive", "--reach", "lan");

        Assert.Equal(2, exit);
        Assert.Contains("--upgrade", output, StringComparison.Ordinal);
    }

    [Fact]
    public void TheNormalRerun_StillRefusesAnOlderImageTag()
    {
        Install020(tag: "0.2.0");
        var terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(terminal, new StringReader(""), new InitEnvironment(_example, null, "0.3.0", (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);

        int exit = command.Run(["--out", _out, "--non-interactive", .. _host]);

        Assert.Equal(1, exit);
        Assert.Contains("./update.sh", terminal.Output, StringComparison.Ordinal);
    }
}
