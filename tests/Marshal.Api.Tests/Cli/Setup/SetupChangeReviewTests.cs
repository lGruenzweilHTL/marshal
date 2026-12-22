using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>What running <c>marshal init</c> again must leave alone, and what it must really apply.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class SetupChangeReviewTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-review-").FullName;
    private readonly string _out;
    private readonly List<string> _chowned = [];
    private FakeTerminal _terminal = new() { IsInteractive = false };

    public SetupChangeReviewTests() => _out = Path.Combine(_root, "install");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private int Run(string version, params string[] args)
    {
        _terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(
            _terminal,
            new StringReader(""),
            new InitEnvironment(_example, null, version, (path, _, _) => { _chowned.Add(path); return true; }, ImageUser.Fallback, Path.Combine(AppContext.BaseDirectory, "templates", "plugins")),
            SetupProbes.None);
        return command.Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna", "--host-gid", "1000", .. args]);
    }

    private void Edit(string relative, Func<string, string> change)
    {
        string path = Path.Combine(_out, relative);
        string before = File.ReadAllText(path);
        string after = change(before);
        Assert.NotEqual(before, after);
        File.WriteAllText(path, after);
    }

    private string Text(string relative) => File.ReadAllText(Path.Combine(_out, relative));

    [Fact]
    public void PrinterSettingsFromTheWebUi_SurviveARerunWithoutChanges()
    {
        Assert.True(Run("1.2.3", "--services", "printers", "--printer-name", "voron", "--printer-url", "http://voron.lan:7125") == 0, _terminal.Output);
        Edit("config/marshal.yaml", text => text.Replace("url: http://voron.lan:7125", "url: http://voron.lan:7125\n    powerSwitch: switch.voron", StringComparison.Ordinal));
        string before = Text("config/marshal.yaml");
        Assert.Contains("switch.voron", before, StringComparison.Ordinal);

        Run("1.2.3");

        Assert.Equal(before, Text("config/marshal.yaml"));
    }

    [Fact]
    public void AfterAnUpdateSwitchedTheTag_AnUneditedComposeIsStillUnedited()
    {
        Assert.True(Run("1.2.3") == 0, _terminal.Output);
        Edit("compose.yaml", text => text.Replace("marshal:1.2.3", "marshal:1.2.4", StringComparison.Ordinal));

        int exit = Run("1.2.4", "--http-port", "8090");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Contains("8090:8080", Text("compose.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void TurningTheConfigEditorOn_GivesMarshalTheExistingConfigFiles()
    {
        Assert.True(Run("1.2.3", "--config-editor", "no") == 0, _terminal.Output);
        _chowned.Clear();

        Assert.True(Run("1.2.3", "--config-editor", "yes") == 0, _terminal.Output);

        string file = Path.Combine(_out, "config", "marshal.yaml");
        Assert.Contains(file, _chowned);
        Assert.True(File.GetUnixFileMode(file).HasFlag(UnixFileMode.GroupWrite));
    }

    [Fact]
    public void AnHttpPortGivenForAFreshInstall_IsUsed_AlsoWhen8080IsFree()
    {
        Assert.True(Run("1.2.3", "--http-port", "38080") == 0, _terminal.Output);

        Assert.Contains("\"38080:8080\"", Text("compose.yaml"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\n  timeZone: Europe/Vienna", "\n  timeZone: Asia/Tokyo")]
    [InlineData("publicUrl: https://10.0.0.35:8443/", "publicUrl: https://marshal.lan:8443/")]
    [InlineData("localhost", "localhost\n      - marshal.lan")]
    public void ValuesSetInTheWebUi_SurviveARerunWithoutChanges(string written, string tuned)
    {
        Assert.True(Run("1.2.3") == 0, _terminal.Output);
        string text = Text("config/marshal.yaml");
        int at = written == "localhost" ? text.IndexOf(written, text.IndexOf("\n  localCertificate:", StringComparison.Ordinal), StringComparison.Ordinal) : text.IndexOf(written, StringComparison.Ordinal);
        Assert.True(at > 0, text);
        string before = text[..at] + tuned + text[(at + written.Length)..];
        File.WriteAllText(Path.Combine(_out, "config", "marshal.yaml"), before);

        int exit = Run("1.2.3");

        Assert.True(exit == 0, _terminal.Output);
        Assert.Equal(before, Text("config/marshal.yaml"));
    }

    [Fact]
    public void AnotherHttpsPort_ChangesThePublicUrl_AndKeepsAddedNames()
    {
        Assert.True(Run("1.2.3") == 0, _terminal.Output);
        ConfigDocument config() => ConfigDocument.Parse(Text("config/marshal.yaml"))!;
        Edit("config/marshal.yaml", text => text.Replace("      - localhost\n", "      - localhost\n      - marshal.lan\n", StringComparison.Ordinal));
        Assert.Contains("marshal.lan", config().List("http.localCertificate.names"));

        Assert.True(Run("1.2.3", "--https-port", "9443") == 0, _terminal.Output);

        Assert.Equal("https://10.0.0.35:9443/", config().Text("notifications.publicUrl"));
        Assert.Contains("marshal.lan", config().List("http.localCertificate.names"));
    }

    [Fact]
    public void ATrustedProxyAddedByHand_SurvivesARerunWithoutChanges()
    {
        Assert.True(Run("1.2.3", "--reach", "domain", "--public-domain", "marshal.example.com") == 0, _terminal.Output);
        string caddy = Assert.Single(ConfigDocument.Parse(Text("config/marshal.yaml"))!.List("http.trustedProxies"));
        Edit("config/marshal.yaml", text =>
        {
            // The entry's own line, or the flow list it is in.
            string line = text.Split('\n').Single(candidate => candidate.Contains(caddy, StringComparison.Ordinal) && !candidate.TrimStart().StartsWith('#'));
            string added = line.Contains('[', StringComparison.Ordinal) ? line.Replace("]", ", 10.0.0.7]", StringComparison.Ordinal) : line + "\n" + line.Replace(caddy, "10.0.0.7", StringComparison.Ordinal);
            return text.Replace(line, added, StringComparison.Ordinal);
        });
        string before = Text("config/marshal.yaml");

        Assert.True(Run("1.2.3") == 0, _terminal.Output);

        Assert.Equal(before, Text("config/marshal.yaml"));
    }

    [Fact]
    public void LeavingTheDomain_IsRememberedOnTheNextRun()
    {
        Assert.True(Run("1.2.3", "--reach", "domain", "--public-domain", "marshal.example.com") == 0, _terminal.Output);
        Assert.True(Run("1.2.3", "--reach", "lan") == 0, _terminal.Output);

        Assert.Equal("lan", SetupStateReader.Read(_out).Value.Draft.Reach);
    }
}
