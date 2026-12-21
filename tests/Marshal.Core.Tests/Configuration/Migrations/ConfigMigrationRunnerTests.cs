using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Configuration.Migrations;

namespace Marshal.Core.Tests.Configuration.Migrations;

public sealed class ConfigMigrationRunnerTests : IDisposable
{
    private const string Marshal = "# my instance\nowner:\n  name: Ada   # me\nmodels:\n  # the old name\n  oldFast: small\n  standard: big\n";

    private readonly string _root = Directory.CreateTempSubdirectory("marshal-migrate-").FullName;
    private readonly List<string> _order = [];
    private readonly RecordingValidator _validator = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Run_RenamedKey_KeepsValueCommentsAndOtherEdits()
    {
        Write("marshal.yaml", Marshal);

        Result<ConfigMigrationReport> result = await Runner(Rename("0.3.0", "models.oldFast", "fast")).RunAsync(new Version(0, 2, 0), new Version(0, 3, 0), Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal(["Renamed models.oldFast to models.fast"], result.Value.Changes);
        Assert.Equal(["marshal.yaml"], result.Value.WrittenFiles);
        Assert.Equal("# my instance\nowner:\n  name: Ada   # me\nmodels:\n  # the old name\n  fast: small\n  standard: big\n", Read("marshal.yaml"));
    }

    [Fact]
    public async Task Run_SecondRun_ChangesNothingAndWritesNothing()
    {
        Write("marshal.yaml", Marshal);
        ConfigMigrationRunner runner = Runner(Rename("0.3.0", "models.oldFast", "fast"));
        await runner.RunAsync(new Version(0, 2, 0), new Version(0, 3, 0), Ct);
        DateTime stamp = File.GetLastWriteTimeUtc(Path.Combine(_root, "marshal.yaml"));
        string after = Read("marshal.yaml");

        Result<ConfigMigrationReport> second = await runner.RunAsync(new Version(0, 2, 0), new Version(0, 3, 0), Ct);

        Assert.True(second.IsSuccess);
        Assert.Empty(second.Value.Changes);
        Assert.Empty(second.Value.WrittenFiles);
        Assert.Equal(after, Read("marshal.yaml"));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(Path.Combine(_root, "marshal.yaml")));
    }

    [Fact]
    public async Task Run_Migrations_RunInOrderOfTargetVersion()
    {
        Write("marshal.yaml", Marshal);

        await Runner(Recorder("0.4.0", "c"), Recorder("0.3.0", "b"), Recorder("0.2.1", "a")).RunAsync(new Version(0, 2, 0), new Version(0, 4, 0), Ct);

        Assert.Equal(["a", "b", "c"], _order);
    }

    [Theory]
    [InlineData("0.2.0", "0.4.0", "b,c")]
    [InlineData("0.3.0", "0.4.0", "c")]
    [InlineData("0.2.0", "0.3.5", "b")]
    [InlineData("0.4.0", "0.5.0", "")]
    [InlineData("0.1.0", "0.2.0", "")]
    [InlineData("0.3.0", "0.3.0", "")]
    public async Task Run_SelectsMigrationsAboveFromAndUpToTarget(string from, string to, string expected)
    {
        Write("marshal.yaml", Marshal);

        await Runner(Recorder("0.3.0", "b"), Recorder("0.4.0", "c")).RunAsync(Version.Parse(from), Version.Parse(to), Ct);

        Assert.Equal(expected.Length == 0 ? [] : expected.Split(','), _order);
    }

    [Fact]
    public async Task Run_NoMigrationInRange_DoesNotValidate()
    {
        Write("marshal.yaml", Marshal);

        await Runner().RunAsync(new Version(0, 1, 0), new Version(0, 2, 0), Ct);

        Assert.Equal(0, _validator.Calls);
    }

    [Fact]
    public async Task Run_MigrationChangesSeveralFiles_WritesAllOfThem()
    {
        Write("marshal.yaml", Marshal);
        Write("risk.yaml", "rules:\n  - tool: a\n");

        Result<ConfigMigrationReport> result = await Runner(
            new Migration("0.3.0", "two", (folder, patcher) =>
            {
                folder.Write("marshal.yaml", folder.Read("marshal.yaml")! + "extra: 1\n");
                folder.Write("risk.yaml", folder.Read("risk.yaml")! + "version: 2\n");
                folder.Write("mcp/new.yaml", "name: x\n");
                return Result.Success<IReadOnlyList<string>>(["touched three files"]);
            })).RunAsync(new Version(0, 2, 0), new Version(0, 3, 0), Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal(["marshal.yaml", "mcp/new.yaml", "risk.yaml"], result.Value.WrittenFiles);
        Assert.Equal("name: x\n", Read("mcp/new.yaml"));
        Assert.EndsWith("version: 2\n", Read("risk.yaml"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_ValidationFails_ReturnsTheKeyAndWritesNothing()
    {
        Write("marshal.yaml", Marshal);
        Write("risk.yaml", "rules: []\n");
        _validator.Problems = [new ConfigValidationError("models.fast", 6, null, "must name a model.")];

        Result<ConfigMigrationReport> result = await Runner(Rename("0.3.0", "models.oldFast", "fast")).RunAsync(new Version(0, 2, 0), new Version(0, 3, 0), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(ConfigMigrationRunner.ValidationFailedCode, result.Error.Code);
        Assert.Contains("models.fast must name a model.", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(Marshal, Read("marshal.yaml"));
        Assert.Equal("rules: []\n", Read("risk.yaml"));
        Assert.Contains("fast: small", _validator.LastFiles!["marshal.yaml"], StringComparison.Ordinal);
        Assert.Equal("rules: []\n", _validator.LastFiles["risk.yaml"]);
    }

    [Fact]
    public async Task Run_MigrationFails_WritesNothingAndSaysWhich()
    {
        Write("marshal.yaml", Marshal);

        Result<ConfigMigrationReport> result = await Runner(
            Rename("0.3.0", "models.oldFast", "fast"),
            new Migration("0.4.0", "breaks", (_, _) => Result.Failure<IReadOnlyList<string>>(new Error("x", "cannot")))).RunAsync(new Version(0, 2, 0), new Version(0, 4, 0), Ct);

        Assert.True(result.IsFailure);
        Assert.Contains("'breaks'", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(Marshal, Read("marshal.yaml"));
    }

    [Fact]
    public async Task Run_RenameOfAMissingKey_IsNotAnError()
    {
        Write("marshal.yaml", "owner:\n  name: Ada\n");

        Result<ConfigMigrationReport> result = await Runner(Rename("0.3.0", "models.oldFast", "fast")).RunAsync(new Version(0, 2, 0), new Version(0, 3, 0), Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Changes);
    }

    private ConfigMigrationRunner Runner(params IConfigMigration[] migrations) =>
        new(new FileConfigFileStore(_root, [new MigrationConfigFileKind()]), new YamlTextPatcher(), _validator, migrations);

    private Migration Recorder(string to, string name) => new(to, name, (_, _) => { _order.Add(name); return Result.Success<IReadOnlyList<string>>([]); });

    // The sample migration of the runner tests: renames a key within its mapping, when the old key exists.
    private static Migration Rename(string to, string path, string newKey) => new(to, $"rename-{path}", (folder, patcher) =>
    {
        string text = folder.Read("marshal.yaml")!;
        Result<string> patched = patcher.Apply(text, [new YamlRenameKeyOperation(path, newKey)]);
        if (patched.IsFailure)
            return patched.Error.Code == YamlPatchErrorCodes.PathNotFound ? Result.Success<IReadOnlyList<string>>([]) : Result.Failure<IReadOnlyList<string>>(patched.Error);

        folder.Write("marshal.yaml", patched.Value);
        return Result.Success<IReadOnlyList<string>>([$"Renamed {path} to {path[..path.LastIndexOf('.')]}.{newKey}"]);
    });

    private void Write(string path, string text)
    {
        string full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private string Read(string path) => File.ReadAllText(Path.Combine(_root, path));

    private sealed class Migration(string to, string name, Func<ConfigFolder, IYamlPatcher, Result<IReadOnlyList<string>>> apply) : IConfigMigration
    {
        public Version To { get; } = Version.Parse(to);

        public string Name { get; } = name;

        public Result<IReadOnlyList<string>> Apply(ConfigFolder folder, IYamlPatcher patcher) => apply(folder, patcher);
    }

    private sealed class RecordingValidator : IConfigCandidateValidator
    {
        public int Calls { get; private set; }

        public IReadOnlyDictionary<string, string>? LastFiles { get; private set; }

        public IReadOnlyList<ConfigValidationError> Problems { get; set; } = [];

        public IReadOnlyList<ConfigValidationError> Validate(IReadOnlyDictionary<string, string> files)
        {
            Calls++;
            LastFiles = files;
            return Problems;
        }
    }
}
