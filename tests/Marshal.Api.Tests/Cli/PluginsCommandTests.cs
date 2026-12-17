using System.Collections;
using Marshal.Api.Cli;

namespace Marshal.Api.Tests.Cli;

public sealed class PluginsCommandTests : IDisposable
{
    private const string Manifest = """
        apiVersion: 1
        id: sunshade
        name: Sunshade
        version: 1.2.0
        description: Sunshades and awnings
        connections:
          api: { auth: { type: header, name: X-Key, format: "{secret}" } }
          weather: { url: "https://api.example.org/", auth: { type: none } }
        settings:
          maxWind: { type: number, default: 40, description: Wind speed }
        tools:
          status:
            description: "Position of every \e[31msunshade."
            parameters: { type: object, properties: {} }
            tier: safe
            trustedOutput: true
          set:
            description: Moves one sunshade.
            parameters: { type: object, properties: {} }
            methods: [GET, POST]
        """;

    // Running it would fail, so an exit code of 0 shows that it only was parsed.
    private const string Script = "throw new Error('ran');\nexport function status() {}\nexport function set() {}\n";

    private readonly string _root = Directory.CreateTempSubdirectory("marshal-plugins-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Valid_PrintsWhatThePluginMayDo()
    {
        string folder = Write(Manifest, Script);
        Directory.CreateDirectory(Path.Combine(folder, "skills", "shade-advice"));
        await File.WriteAllTextAsync(Path.Combine(folder, "skills", "shade-advice", "SKILL.md"), "---\nname: shade-advice\ndescription: When to close.\n---\nAt noon.\n", Ct);

        int exit = await Command().RunAsync(["validate", folder + "/"], Ct);

        Assert.Equal((0, ""), (exit, _error.ToString()));
        Assert.Equal("""
            sunshade 1.2.0 is valid.

            Tools:
              sunshade.status  safe, trusted output, GET
              sunshade.set     confirm, untrusted output, GET POST, persists
            Connections:
              api      URL set by the user, header X-Key
              weather  https://api.example.org/, no authentication
            Settings:
              maxWind  default 40
            Skills:
              shade-advice  When to close.

            """.ReplaceLineEndings("\n"), _output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task SeveralErrors_AllPrintedWithPosition()
    {
        string folder = Write(Manifest + "\nports: [1]\n", "export function status( {");

        int exit = await Command().RunAsync(["validate", folder], Ct);

        Assert.Equal((1, ""), (exit, _output.ToString()));
        string[] lines = _error.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains(lines, line => line.StartsWith("plugin.yaml:21:", StringComparison.Ordinal) && line.Contains("ports", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("plugin.js:1:", StringComparison.Ordinal));
        Assert.DoesNotContain('\e', _error.ToString());
    }

    [Fact]
    public async Task MissingFolder_Fails()
    {
        Assert.Equal(1, await Command().RunAsync(["validate", Path.Combine(_root, "nothing")], Ct));
        Assert.Contains("does not exist", _error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("validate")]
    [InlineData("install", "x")]
    [InlineData("validate", "a", "b")]
    public async Task WrongArguments_Usage(params string[] args)
    {
        Assert.Equal(2, await Command().RunAsync(args, Ct));
        Assert.Contains("marshal plugins validate <dir>", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EntryPoint_NeedsNoConfigurationOrDatabase()
    {
        Assert.True(MarshalCli.IsCommand(["plugins", "validate", "x"]));
        var environment = new Hashtable { ["MARSHAL__Paths__Config"] = Path.Combine(_root, "no-config"), ["MARSHAL__Paths__Data"] = Path.Combine(_root, "data") };

        Assert.Equal(0, await MarshalCli.RunAsync(["plugins", "validate", Write(Manifest, Script)], environment));

        Assert.False(Directory.Exists(Path.Combine(_root, "data")));
    }

    private PluginsCommand Command() => new(_output, _error);

    private string Write(string manifest, string script)
    {
        string folder = Path.Combine(_root, "sunshade");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "plugin.yaml"), manifest);
        File.WriteAllText(Path.Combine(folder, "plugin.js"), script);
        return folder;
    }
}
