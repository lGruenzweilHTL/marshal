using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class InitCommandTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-init-cmd-").FullName;
    private readonly string _out;
    private readonly FakeTerminal _terminal = new() { IsInteractive = false };
    private readonly List<(string Path, int Uid, int Gid)> _owners = [];

    public InitCommandTests()
    {
        _out = Path.Combine(_root, "install");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private InitCommand Command(string? updateScript = "#!/bin/sh\nexit 1\n", string? example = null, string stdin = "", SetupProbes? probes = null)
    {
        string? scriptPath = null;
        if (updateScript is not null)
        {
            scriptPath = Path.Combine(_root, "update.sh.source");
            File.WriteAllText(scriptPath, updateScript);
        }

        return new InitCommand(
            _terminal,
            new StringReader(stdin),
            new InitEnvironment(example ?? _example, scriptPath, "1.2.3", (path, uid, gid) =>
            {
                _owners.Add((Path.GetRelativePath(_out, path), uid, gid));
                return true;
            }, ImageUser.Fallback),
            probes ?? SetupProbes.None);
    }

    private string Secret(string name, string value)
    {
        string path = Path.Combine(_root, $"{name}.txt");
        File.WriteAllText(path, value + "\n");
        return path;
    }

    [Fact]
    public void Interactive_WritesTheFilesAndPrintsTheNextSteps()
    {
        // language, demo, HA url, provider, endpoint, fast, standard, embedding, reach, address, port, editor, login, searxng, review: all defaults
        _terminal.Type("", "", "", "", "", "", "", "", "", "", "", "", "", "", "");

        int exit = Command().Run(["--out", _out]);

        Assert.Equal(0, exit);
        Assert.True(File.Exists(Path.Combine(_out, "compose.yaml")));
        Assert.True(File.Exists(Path.Combine(_out, "config", "marshal.yaml")));
        Assert.Contains("docker compose up -d", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", _terminal.Output, StringComparison.Ordinal);
        Assert.StartsWith("┌  Marshal setup\n", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Interactive_WithoutATerminal_TheLessThanInputGoesBack_AndTheOutputStaysPlain()
    {
        // language, demo, HA url, provider (back to the HA url), HA url, provider ... review
        _terminal.Type("", "", "", "<", "http://ha.local:8123", "tok", "", "", "", "", "", "", "", "", "", "", "", "", "");

        int exit = Command().Run(["--out", _out]);

        Assert.Equal(0, exit);
        Assert.Equal("tok", File.ReadAllText(Path.Combine(_out, "secrets", "ha_token")));
        Assert.Contains("url: http://ha.local:8123", File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml")), StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("tok", _terminal.Output.Replace("token", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Interactive_AnswersAreUsed_AndSecretsStayOutOfTheOutput()
    {
        // language Deutsch, demo, HA url, provider Anthropic, key, fast, standard, embedding source, embedding, reach, address, port, login, searxng, review
        _terminal.Type("2", "", "", "2", "sk-ant-secret", "", "", "", "", "", "", "", "", "", "", "");

        int exit = Command().Run(["--out", _out]);

        Assert.Equal(0, exit);
        Assert.Equal("sk-ant-secret", File.ReadAllText(Path.Combine(_out, "secrets", "anthropic_key")));
        Assert.DoesNotContain("sk-ant-secret", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void NonInteractive_AnswersFileAndSecretFile_WriteEverything()
    {
        string answers = Path.Combine(_root, "answers.yaml");
        File.WriteAllText(answers, "language: de\nprovider: anthropic\nhaUrl: http://ha.local:8123\ntrustedProxies: [10.0.0.0/8]\npublicDomain: marshal.example.com\n");

        int exit = Command().Run(["--out", _out, "--non-interactive", "--answers", answers, "--secret", $"anthropic_key=@{Secret("anthropic_key", "sk-1")}", "--secret", $"ha_token=@{Secret("ha_token", "tok-2")}"]);

        Assert.Equal(0, exit);
        Assert.Equal("sk-1", File.ReadAllText(Path.Combine(_out, "secrets", "anthropic_key")));
        Assert.Equal("tok-2", File.ReadAllText(Path.Combine(_out, "secrets", "ha_token")));
        Assert.Contains("language: de", File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml")), StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void NonInteractive_OptionsOverrideTheAnswersFile()
    {
        string answers = Path.Combine(_root, "answers.yaml");
        File.WriteAllText(answers, "language: de\n");

        int exit = Command().Run(["--out", _out, "--non-interactive", "--answers", answers, "--language", "en", "--fast-model", "qwen3:4b"]);

        Assert.Equal(0, exit);
        string yaml = File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml"));
        Assert.Contains("language: en", yaml, StringComparison.Ordinal);
        Assert.Contains("model: \"qwen3:4b\"", yaml, StringComparison.Ordinal);
    }

    [Fact]
    public void NonInteractive_SecretFromStandardInput()
    {
        int exit = Command(stdin: "sk-from-stdin\n").Run(["--out", _out, "--non-interactive", "--provider", "anthropic", "--secret", "anthropic_key=-"]);

        Assert.Equal(0, exit);
        Assert.Equal("sk-from-stdin", File.ReadAllText(Path.Combine(_out, "secrets", "anthropic_key")));
    }

    [Fact]
    public void NonInteractive_MissingSecret_ListsItAndWritesNothing()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--provider", "anthropic"]);

        Assert.NotEqual(0, exit);
        Assert.Contains("anthropic_key", _terminal.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_out));
    }

    [Fact]
    public void NonInteractive_InvalidAnswer_FailsNamingTheAnswer()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--trusted-proxies", "10.0.0.300", "--public-domain", "marshal.example.com"]);

        Assert.NotEqual(0, exit);
        Assert.Contains("proxyAddress", _terminal.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_out));
    }

    [Theory]
    [InlineData("marshal.test:9443")]
    [InlineData("")]
    public void NonInteractive_ProxyWithAnInvalidOrMissingDomain_FailsNamingTheAnswer_NoStackTrace(string domain)
    {
        string[] domainOption = domain.Length == 0 ? [] : ["--public-domain", domain];

        int exit = Command().Run(["--out", _out, "--non-interactive", "--reach", "proxy", "--proxy-location", "host", .. domainOption]);

        Assert.Equal(1, exit);
        Assert.Contains("publicDomain", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", _terminal.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_out));
    }

    [Fact]
    public void NonInteractive_HostFacts_FeedTheLanAddressAndTheNames()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "claude-dev", "--host-timezone", "Europe/Vienna", "--used-ports", "8443"]);

        Assert.Equal(0, exit);
        string yaml = File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml"));
        Assert.Contains("https://10.0.0.35:8444/", yaml, StringComparison.Ordinal);
        Assert.Contains("timeZone: Europe/Vienna", yaml, StringComparison.Ordinal);
        Assert.Contains("- \"8444:8443\"", File.ReadAllText(Path.Combine(_out, "compose.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void NonInteractive_WrongHostFact_FailsNamingTheOption()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--gpu", "maybe"]);

        Assert.Equal(2, exit);
        Assert.Contains("--gpu", _terminal.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_out));
    }

    [Fact]
    public void NonInteractive_PublicDomainAlone_MeansTheBundledCaddy()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--public-domain", "marshal.example.com"]);

        Assert.Equal(0, exit);
        Assert.True(File.Exists(Path.Combine(_out, "caddy", "Caddyfile")));
    }

    [Fact]
    public void NonInteractive_PublicDomainWithTrustedProxies_MeansAProxyOnAnotherMachine()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--public-domain", "marshal.example.com", "--trusted-proxies", "10.0.0.5"]);

        Assert.Equal(0, exit);
        Assert.False(File.Exists(Path.Combine(_out, "caddy", "Caddyfile")));
        Assert.Contains("10.0.0.5", File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void NonInteractive_EmbeddingEndpointAlone_MeansAnotherServer()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--provider", "anthropic", "--embedding-endpoint", "http://10.0.0.9:11434", "--secret", $"anthropic_key=@{Secret("anthropic_key", "sk-1")}"]);

        Assert.Equal(0, exit);
        Assert.Contains("endpoint: \"http://10.0.0.9:11434\"", File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml")), StringComparison.Ordinal);
        Assert.DoesNotContain("ollama/ollama", File.ReadAllText(Path.Combine(_out, "compose.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void SecretAsAnOptionValue_IsRefusedAndNeverPrinted()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--provider", "anthropic", "--anthropic-key", "sk-literal"]);

        Assert.Equal(2, exit);
        Assert.DoesNotContain("sk-literal", _terminal.Output, StringComparison.Ordinal);
        Assert.Contains("--secret", _terminal.Output, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_out));
    }

    [Fact]
    public void SecretWithALiteralValue_IsRefused()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--provider", "anthropic", "--secret", "anthropic_key=sk-literal"]);

        Assert.Equal(2, exit);
        Assert.DoesNotContain("sk-literal", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownOption_IsAUsageError()
    {
        Assert.Equal(2, Command().Run(["--out", _out, "--non-interactive", "--frobnicate", "1"]));
    }

    [Fact]
    public void UpdateScript_IsWrittenExecutable_AndSkippedWhenTheBuildHasNone()
    {
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive"]));
        string script = Path.Combine(_out, "update.sh");
        Assert.Equal("#!/bin/sh\nexit 1\n", File.ReadAllText(script));
        Assert.True(File.GetUnixFileMode(script).HasFlag(UnixFileMode.UserExecute));

        string other = Path.Combine(_root, "other");
        Assert.Equal(0, Command(updateScript: null).Run(["--out", other, "--non-interactive"]));
        Assert.False(File.Exists(Path.Combine(other, "update.sh")));
    }

    [Fact]
    public void HostUid_OwnsTheOperatorFiles_AndTheImageUserTheSecrets()
    {
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive", "--provider", "anthropic", "--secret", $"anthropic_key=@{Secret("k", "sk")}", "--host-uid", "1000"]));

        Assert.Contains(("compose.yaml", 1000, 1000), _owners);
        Assert.Contains(("secrets/anthropic_key", 1654, 1654), _owners);
    }

    [Theory]
    [InlineData("1000", "1000", 1000)]
    [InlineData("0", "0", 1654)]
    [InlineData("1000", "", 1654)]
    public void HostGid_IsTheGroupOfTheConfigFolder_ExceptForRootOrWithoutOne(string uid, string gid, int expected)
    {
        string[] gidOptions = gid.Length > 0 ? ["--host-gid", gid] : [];
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive", "--host-uid", uid, .. gidOptions]));

        Assert.Contains(("config/marshal.yaml", int.Parse(uid, System.Globalization.CultureInfo.InvariantCulture), expected), _owners);
        string compose = File.ReadAllText(Path.Combine(_out, "compose.yaml"));
        Assert.Equal(expected is not 1654, compose.Contains("group_add", StringComparison.Ordinal));
    }

    [Fact]
    public void HttpPort_IsPrintedInTheNextSteps_AndWritten()
    {
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive", "--used-ports", "8080", "--http-port", "8082", "--host-address", "10.0.0.35"]));

        Assert.Contains("8082:8080", File.ReadAllText(Path.Combine(_out, "compose.yaml")), StringComparison.Ordinal);
        string output = _terminal.Output;
        Assert.Contains(":8082/", output, StringComparison.Ordinal);
        Assert.DoesNotContain(":8080/", output, StringComparison.Ordinal);
    }

    [Fact]
    public void HostNameThatIsNoCertificateName_DoesNotFailTheValidation()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--host-name", "my_box", "--host-address", "10.0.0.35"]);

        Assert.Equal(0, exit);
        string main = File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml"));
        Assert.DoesNotContain("my_box", main, StringComparison.Ordinal);
        Assert.Contains("my_box", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void ServicesThatWorkOnlyLater_AreListedAgainAtTheEnd()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--reach", "domain", "--public-domain", "marshal.example.com", "--services", "sso", "--oidc-authority", "https://auth.example.com/", "--secret", $"oidc_client=@{Secret("oidc", "s")}"]);

        Assert.True(exit == 0, _terminal.Output);
        string output = _terminal.Output;
        Assert.Contains("Still to do:", output, StringComparison.Ordinal);
        Assert.Contains("https://marshal.example.com/signin-oidc/oidc", output[output.IndexOf("Still to do:", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    [Fact]
    public void HostGid_NeedsANumber()
    {
        Assert.Equal(2, Command().Run(["--out", _out, "--non-interactive", "--host-gid", "staff"]));
    }

    [Fact]
    public void ExistingFiles_AreKeptAndNamed_UnlessForced()
    {
        // Not a complete install (compose.yaml is missing): every file that exists is kept unless the operator says otherwise.
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive"]));
        string main = Path.Combine(_out, "config", "marshal.yaml");
        File.AppendAllText(main, "# mine\n");
        File.Delete(Path.Combine(_out, "compose.yaml"));

        int exit = Command().Run(["--out", _out, "--non-interactive"]);

        Assert.Equal(0, exit);
        Assert.EndsWith("# mine\n", File.ReadAllText(main), StringComparison.Ordinal);
        Assert.Contains("config/marshal.yaml", _terminal.Output, StringComparison.Ordinal);
        Assert.Contains("kept", _terminal.Output, StringComparison.OrdinalIgnoreCase);

        File.Delete(Path.Combine(_out, "compose.yaml"));
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive", "--force"]));
        Assert.DoesNotContain("# mine", File.ReadAllText(main), StringComparison.Ordinal);
    }

    [Fact]
    public void Force_BacksUpWhatItReplaces_ByteForByte()
    {
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive"]));
        string main = Path.Combine(_out, "config", "marshal.yaml");
        File.AppendAllText(main, "# mine\n");
        byte[] mine = File.ReadAllBytes(main);
        File.Delete(Path.Combine(_out, "compose.yaml"));

        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive", "--force"]));

        string backup = Assert.Single(Directory.GetDirectories(Path.Combine(_out, "backups")));
        Assert.Equal(mine, File.ReadAllBytes(Path.Combine(backup, "config", "marshal.yaml")));
        Assert.Contains("backups/", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Force_WithABackupThatFails_WritesNothing_AndExitsWithOne()
    {
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive"]));
        string main = Path.Combine(_out, "config", "marshal.yaml");
        File.AppendAllText(main, "# mine\n");
        File.Delete(Path.Combine(_out, "compose.yaml"));
        File.WriteAllText(Path.Combine(_out, "backups"), "in the way");

        int exit = Command().Run(["--out", _out, "--non-interactive", "--force"]);

        Assert.Equal(1, exit);
        Assert.EndsWith("# mine\n", File.ReadAllText(main), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_out, "compose.yaml")));
        Assert.Contains("Nothing was written", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void CompleteInstall_ChangesSettings_AndKeepsTheEditsOfTheOperator()
    {
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive"]));
        string main = Path.Combine(_out, "config", "marshal.yaml");
        File.AppendAllText(main, "# mine\n");

        int exit = Command().Run(["--out", _out, "--non-interactive"]);

        Assert.Equal(0, exit);
        Assert.EndsWith("# mine\n", File.ReadAllText(main), StringComparison.Ordinal);
        Assert.Contains("Nothing changed", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidResult_ShowsTheKeyAndFails()
    {
        string example = Path.Combine(_root, "example");
        CopyDirectory(_example, example);
        string main = Path.Combine(example, "marshal.yaml");
        File.WriteAllText(main, File.ReadAllText(main).Replace("maxSteps: 8", "maxSteps: 0", StringComparison.Ordinal));

        int exit = Command(example: example).Run(["--out", _out, "--non-interactive"]);

        Assert.Equal(1, exit);
        Assert.Contains("agent.maxSteps", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("docker compose up -d", _terminal.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Prompter_NonInteractive_NeverReadsTheTerminal()
    {
        // No lines queued: reading one would end the input.
        Assert.Equal(0, Command().Run(["--out", _out, "--non-interactive"]));
    }

    private sealed class WarningProbe(string message) : ISetupProbe
    {
        public Task<ProbeResult> ProbeAsync(SetupDraft draft, CancellationToken cancellationToken) =>
            Task.FromResult(new ProbeResult(ProbeStatus.Warning, message));
    }

    [Fact]
    public void NonInteractive_AWarningIsPrintedAndNeverBlocks()
    {
        var probes = new SetupProbes(new WarningProbe("Home Assistant refused the access token."), SetupProbes.None.ChatServer, SetupProbes.None.EmbeddingServer);

        int exit = Command(probes: probes).Run(["--out", _out, "--non-interactive", "--ha-url", "http://ha.local:8123", "--secret", $"ha_token=@{Secret("ha_token", "tok-secret")}"]);

        Assert.Equal(0, exit);
        Assert.Contains("▲  Home Assistant refused the access token.", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("tok-secret", _terminal.Output, StringComparison.Ordinal);
        Assert.Equal("tok-secret", File.ReadAllText(Path.Combine(_out, "secrets", "ha_token")));
    }

    [Fact]
    public void NonInteractive_Localhost_IsWrittenAsTheHostName()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--model-endpoint", "http://localhost:11434"]);

        Assert.Equal(0, exit);
        Assert.Contains("endpoint: \"http://host.docker.internal:11434/\"", File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void NonInteractive_AnAnswerForAStepThatDoesNotApply_IsNamedAndNotWritten()
    {
        int exit = Command().Run(["--out", _out, "--non-interactive", "--demo", "yes", "--ha-url", "http://ha.local:8123"]);

        Assert.Equal(0, exit);
        Assert.Contains("haUrl was given but does not apply", _terminal.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("ha.local", File.ReadAllText(Path.Combine(_out, "config", "marshal.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void Init_IsDispatchedAsACommand()
    {
        Assert.True(Marshal.Api.Cli.MarshalCli.IsCommand(["init", "--out", "x"]));
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)));
    }
}
