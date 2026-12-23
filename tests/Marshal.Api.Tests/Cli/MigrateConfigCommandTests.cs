using Marshal.Api.Cli.Setup;
using Marshal.Abstractions;
using Marshal.Api.Cli;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Configuration.Migrations;

namespace Marshal.Api.Tests.Cli;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class MigrateConfigCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-migratecmd-").FullName;
    private readonly string _config;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly List<(string Path, int Uid, int Gid)> _owned = [];
    private readonly List<ConfigValidationError> _problems = [];

    public MigrateConfigCommandTests()
    {
        _config = Path.Combine(_root, "config");
        Directory.CreateDirectory(_config);
        File.WriteAllText(Path.Combine(_config, "marshal.yaml"), "# c\nmodels:\n  oldFast: a\n");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Run_MigrationDue_RewritesTheFileListsTheChangeAndHandsItToTheHost()
    {
        int exit = await Command("0.3.0").RunAsync(["--from", "0.2.0", "--dir", _config, "--host-uid", "1000"], Ct);

        Assert.Equal(0, exit);
        Assert.Equal("# c\nmodels:\n  fast: a\n", File.ReadAllText(Path.Combine(_config, "marshal.yaml")));
        Assert.Contains("Renamed models.oldFast to models.fast", _output.ToString(), StringComparison.Ordinal);
        // Only the owner: the group stays (Marshal's group 1654 when the config editor is on).
        Assert.Equal([(Path.Combine(_config, "marshal.yaml"), 1000, SystemOwnership.KeepGroup)], _owned);
    }

    [Fact]
    public async Task Run_NothingToDo_SaysSoAndChangesNothing()
    {
        int exit = await Command("0.2.0").RunAsync(["--from", "0.2.0", "--dir", _config], Ct);

        Assert.Equal(0, exit);
        Assert.Contains("No config changes needed", _output.ToString(), StringComparison.Ordinal);
        Assert.Equal("# c\nmodels:\n  oldFast: a\n", File.ReadAllText(Path.Combine(_config, "marshal.yaml")));
        Assert.Empty(_owned);
    }

    [Fact]
    public async Task Run_TargetVersionWithPrereleaseAndBuild_IsComparedByItsNumbers()
    {
        int exit = await Command("0.3.0-rc.1+abc").RunAsync(["--from", "v0.2.0", "--dir", _config], Ct);

        Assert.Equal(0, exit);
        Assert.Contains("Renamed", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_InvalidResult_FailsAndLeavesTheFiles()
    {
        _problems.Add(new ConfigValidationError("models.fast", null, null, "must be set."));

        int exit = await Command("0.3.0").RunAsync(["--from", "0.2.0", "--dir", _config], Ct);

        Assert.Equal(1, exit);
        Assert.Contains("models.fast must be set.", _error.ToString(), StringComparison.Ordinal);
        Assert.Equal("# c\nmodels:\n  oldFast: a\n", File.ReadAllText(Path.Combine(_config, "marshal.yaml")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("--from 0.2.0")]
    [InlineData("--dir X")]
    [InlineData("--from nonsense --dir X")]
    [InlineData("--from 0.2.0 --dir X --host-uid abc")]
    [InlineData("--from 0.2.0 --dir X --bogus 1")]
    public async Task Run_BadArguments_PrintsUsage(string line)
    {
        string[] args = line.Length == 0 ? [] : line.Replace("X", _config, StringComparison.Ordinal).Split(' ');

        int exit = await Command("0.3.0").RunAsync(args, Ct);

        Assert.Equal(2, exit);
        Assert.Contains("Usage:", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_MissingDirectory_Fails()
    {
        int exit = await Command("0.3.0").RunAsync(["--from", "0.2.0", "--dir", Path.Combine(_root, "nope")], Ct);

        Assert.Equal(1, exit);
        Assert.Contains("does not exist", _error.ToString(), StringComparison.Ordinal);
    }

    private MigrateConfigCommand Command(string version) => new(
        [new RenameMigration()],
        new FixedValidator(_problems),
        version,
        (path, uid, gid) => { _owned.Add((path, uid, gid)); return true; },
        _output,
        _error);

    private sealed class RenameMigration : IConfigMigration
    {
        public Version To => new(0, 3, 0);

        public string Name => "rename";

        public Result<IReadOnlyList<string>> Apply(ConfigFolder folder, IYamlPatcher patcher)
        {
            Result<string> patched = patcher.Apply(folder.Read("marshal.yaml")!, [new YamlRenameKeyOperation("models.oldFast", "fast")]);
            if (patched.IsFailure)
                return Result.Success<IReadOnlyList<string>>([]);
            folder.Write("marshal.yaml", patched.Value);
            return Result.Success<IReadOnlyList<string>>(["Renamed models.oldFast to models.fast"]);
        }
    }

    private sealed class FixedValidator(List<ConfigValidationError> problems) : IConfigCandidateValidator
    {
        public IReadOnlyList<ConfigValidationError> Validate(IReadOnlyDictionary<string, string> files) => problems;
    }
}
