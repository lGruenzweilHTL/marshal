using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>
/// What <c>marshal init --from-installer --result &lt;file&gt;</c> hands to <c>install.sh</c>: no "next steps" of its own,
/// and the facts of the finished setup (ports, links, models), also after a run that changed nothing.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class InstallResultTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private static readonly string[] _host = ["--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna"];

    private readonly string _root = Directory.CreateTempSubdirectory("marshal-result-").FullName;
    private readonly string _out;
    private readonly string _result;
    private FakeTerminal _terminal = new() { IsInteractive = false };

    public InstallResultTests()
    {
        _out = Path.Combine(_root, "install");
        _result = Path.Combine(_root, "result");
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
        return command.Run(["--out", _out, "--non-interactive", .. _host, .. args]);
    }

    private ILookup<string, string> Result() =>
        File.ReadAllLines(_result).Where(line => line.Contains('=', StringComparison.Ordinal))
            .Select(line => line.Split('=', 2)).ToLookup(parts => parts[0], parts => parts[1]);

    [Fact]
    public void FromInstaller_PrintsNoNextSteps_AndNoClosingClaimThatMarshalIsSetUp()
    {
        int exit = Run("--from-installer", "--result", _result);

        Assert.Equal(0, exit);
        Assert.DoesNotContain("Next steps", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("docker compose up", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("Marshal is set up", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutFromInstaller_TheNextStepsStayForAPlainRun()
    {
        Assert.Equal(0, Run());

        Assert.Contains("Next steps", _terminal.Output, StringComparison.Ordinal);
        Assert.Contains("Marshal is set up", _terminal.Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "https://10.0.0.35:8443/ or https://localhost:8443/")]
    [InlineData("marshal.example.com", "https://marshal.example.com/")]
    public void PlainRun_NamesTheSetupCodeAndTheHttpsLinks(string domain, string links)
    {
        Assert.Equal(0, domain.Length > 0 ? Run("--public-domain", domain) : Run());

        Assert.Contains("docker compose exec marshal marshal setup-code", _terminal.Output, StringComparison.Ordinal);
        Assert.Contains($"Open {links} ", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("<this host>", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void PlainRun_PullsOnlyTheModelsOfTheBundledOllama()
    {
        Assert.Equal(0, Run("--provider", "openai-compatible", "--model-endpoint", "http://models.lan:8000", "--embedding-source", "bundled", "--fast-model", "chat-a", "--standard-model", "chat-b", "--embedding-model", "embed"));

        Assert.Contains("ollama pull embed", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ollama pull chat-", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Lan_ResultHasThePortsAndTheLinksWithRealAddresses()
    {
        Assert.Equal(0, Run("--from-installer", "--result", _result, "--used-ports", "8080,8443"));

        ILookup<string, string> result = Result();
        Assert.Equal(["lan"], result["reach"]);
        Assert.Equal(["8081"], result["http_port"]);
        Assert.Equal(["8444"], result["https_port"]);
        Assert.Equal(["https://10.0.0.35:8444/", "https://localhost:8444/"], result["link"]);
        Assert.Equal(["http://10.0.0.35:8081"], result["token_url"]);
        Assert.Equal(["yes"], result["changed"]);
        Assert.Empty(result["demo"]);
    }

    [Fact]
    public void Domain_ResultHasOnlyThePublicLink_AndNoHttpsPort()
    {
        Assert.Equal(0, Run("--from-installer", "--result", _result, "--public-domain", "marshal.example.com"));

        ILookup<string, string> result = Result();
        Assert.Equal(["domain"], result["reach"]);
        Assert.Equal(["https://marshal.example.com/"], result["link"]);
        Assert.Empty(result["https_port"]);
        Assert.Equal(["8080"], result["http_port"]);
    }

    [Fact]
    public void BundledOllama_ModelsAreListedOnce_AndAnExternalServerHasNone()
    {
        Assert.Equal(0, Run("--from-installer", "--result", _result, "--fast-model", "smollm2:135m", "--standard-model", "smollm2:135m", "--embedding-model", "all-minilm"));
        Assert.Equal(["smollm2:135m", "all-minilm"], Result()["ollama_model"]);

        string other = Path.Combine(_root, "other");
        Assert.Equal(0, new InitCommand(new FakeTerminal { IsInteractive = false }, new StringReader(""),
            new InitEnvironment(_example, null, "1.2.3", (_, _, _) => true, ImageUser.Fallback), SetupProbes.None)
            .Run(["--out", other, "--non-interactive", "--result", _result, "--model-endpoint", "http://models.lan:11434", "--embedding-source", "same", "--fast-model", "a", "--standard-model", "a", "--embedding-model", "e"]));
        Assert.Empty(Result()["ollama_model"]);
    }

    [Fact]
    public void Demo_ResultSaysSo()
    {
        Assert.Equal(0, Run("--from-installer", "--result", _result, "--demo", "yes"));

        Assert.Equal(["yes"], Result()["demo"]);
    }

    [Fact]
    public void HomeAssistant_IsInTheResult_WhenItIsConfigured()
    {
        string token = Path.Combine(_root, "ha.txt");
        File.WriteAllText(token, "tok\n");
        Assert.Equal(0, Run("--from-installer", "--result", _result, "--ha-url", "http://ha.lan:8123", "--secret", $"ha_token=@{token}"));

        Assert.Equal(["yes"], Result()["home_assistant"]);
    }

    [Fact]
    public void Rerun_WithoutChanges_StillWritesTheResult_WithChangedNo()
    {
        Assert.Equal(0, Run("--from-installer", "--result", _result, "--fast-model", "smollm2:135m", "--standard-model", "smollm2:135m"));

        int exit = Run("--from-installer", "--result", _result, "--used-ports", "8080,8443");

        Assert.Equal(0, exit);
        Assert.Contains("Nothing changed", _terminal.Output, StringComparison.Ordinal);
        ILookup<string, string> result = Result();
        Assert.Equal(["no"], result["changed"]);
        Assert.Equal(["8080"], result["http_port"]);
        Assert.Equal(["smollm2:135m", "bge-m3"], result["ollama_model"]);
    }

    [Fact]
    public void Failure_WritesNoResult()
    {
        Assert.Equal(2, Run("--from-installer", "--result", _result, "--gpu", "maybe"));

        Assert.False(File.Exists(_result));
    }

    [Fact]
    public void TheResultNeverHoldsASecret()
    {
        string token = Path.Combine(_root, "ha.txt");
        File.WriteAllText(token, "super-secret-token\n");
        Assert.Equal(0, Run("--from-installer", "--result", _result, "--ha-url", "http://ha.lan:8123", "--secret", $"ha_token=@{token}"));

        Assert.DoesNotContain("super-secret-token", File.ReadAllText(_result), StringComparison.Ordinal);
    }
}
