using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>What the operator removes in a re-run is gone from every file, so no config refers to a secret that is not there.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class SetupChangeRemovalTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-removal-").FullName;
    private readonly string _out;
    private readonly string _key;
    private FakeTerminal _terminal = new() { IsInteractive = false };

    public SetupChangeRemovalTests()
    {
        _out = Path.Combine(_root, "install");
        string path = Path.Combine(_root, "key.txt");
        File.WriteAllText(path, "value-of-the-secret");
        _key = "@" + path;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private int Run(params string[] args)
    {
        _terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(
            _terminal,
            new StringReader(""),
            new InitEnvironment(_example, null, "1.2.3", (_, _, _) => true, ImageUser.Fallback, Path.Combine(AppContext.BaseDirectory, "templates", "plugins")),
            SetupProbes.None);
        return command.Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "box", .. args]);
    }

    private string Text(string relative) => File.ReadAllText(Path.Combine(_out, relative));

    [Fact]
    public void SingleSignOnTurnedOff_IsRemoved_AndTheLocalLoginStays()
    {
        Assert.True(Run("--reach", "domain", "--public-domain", "marshal.example.com", "--services", "sso", "--oidc-authority", "https://login.example.org/", "--secret", $"oidc_client={_key}") == 0, _terminal.Output);

        int exit = Run("--services", "none");

        Assert.True(exit == 0, _terminal.Output);
        Assert.DoesNotContain("login.example.org", Text("config/marshal.yaml"), StringComparison.Ordinal);
        Assert.Contains("name: local", Text("config/marshal.yaml"), StringComparison.Ordinal);
        Assert.DoesNotContain("oidc_client", Text("compose.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void McpServerTurnedOff_ItsFileIsRemoved_AndIsInTheBackup()
    {
        Assert.True(Run("--services", "mcp", "--mcp-id", "search", "--mcp-url", "http://search.lan/mcp", "--secret", $"mcp_search={_key}") == 0, _terminal.Output);

        int exit = Run("--services", "none");

        Assert.True(exit == 0, _terminal.Output);
        Assert.False(File.Exists(Path.Combine(_out, "config", "mcp", "search.yaml")));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(_out, "backups"), "search.yaml", SearchOption.AllDirectories));
        Assert.DoesNotContain("mcp_search", Text("compose.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public void OneOfTwoMcpServersRemoved_OnlyItsFileGoes()
    {
        Assert.True(Run("--services", "mcp", "--mcp-id", "search", "--mcp-url", "http://search.lan/mcp") == 0, _terminal.Output);
        File.WriteAllText(Path.Combine(_out, "config", "mcp", "zoo.yaml"), "id: zoo\ntransport: http\nurl: http://zoo.lan/mcp\nuntrusted: true\n");
        ExistingInstall existing = SetupStateReader.Read(_out).Value;
        SetupDraft updated = SetupStateReader.Read(_out).Value.Draft;
        Assert.Equal(1, updated.Data("mcp").Items.RemoveAll(item => item.Get("mcpId") == "search"));
        var writer = new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => true);

        SetupChangeResult result = new SetupChange(new Marshal.Core.Configuration.Editing.YamlTextPatcher(), writer, _out, _example, Path.Combine(AppContext.BaseDirectory, "templates", "plugins"), () => DateTime.Now).Apply(existing, updated).Value;

        Assert.Empty(result.NotApplied);
        Assert.False(File.Exists(Path.Combine(_out, "config", "mcp", "search.yaml")));
        Assert.True(File.Exists(Path.Combine(_out, "config", "mcp", "zoo.yaml")));
    }

    [Fact]
    public void HomeAssistantRemoved_ItsMcpServerGoesToo()
    {
        Assert.True(Run("--ha-url", "http://ha.lan:8123", "--secret", $"ha_token={_key}") == 0, _terminal.Output);
        ExistingInstall existing = SetupStateReader.Read(_out).Value;
        SetupDraft updated = SetupStateReader.Read(_out).Value.Draft;
        updated.HaUrl = "";
        updated.Secrets.Remove("ha_token");
        var writer = new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => true);

        SetupChangeResult result = new SetupChange(new Marshal.Core.Configuration.Editing.YamlTextPatcher(), writer, _out, _example, Path.Combine(AppContext.BaseDirectory, "templates", "plugins"), () => DateTime.Now).Apply(existing, updated).Value;

        Assert.Empty(result.NotApplied);
        Assert.False(File.Exists(Path.Combine(_out, "config", "mcp", "ha.yaml")));
        Assert.DoesNotContain("ha_token", Text("compose.yaml"), StringComparison.Ordinal);
        Assert.DoesNotContain("http://ha.lan:8123", Text("config/marshal.yaml"), StringComparison.Ordinal);
    }
}
