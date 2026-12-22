using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>The backup comes before every change, is byte for byte, and a change without its backup does not happen.</summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class SetupChangeBackupTests : IDisposable
{
    private static readonly string _example = Path.Combine(AppContext.BaseDirectory, "config.example");
    private static readonly string _templates = Path.Combine(AppContext.BaseDirectory, "templates", "plugins");
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-backup-").FullName;
    private readonly string _out;

    public SetupChangeBackupTests() => _out = Path.Combine(_root, "install");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private int Run(out string output, params string[] args)
    {
        var terminal = new FakeTerminal { IsInteractive = false };
        var command = new InitCommand(terminal, new StringReader(""), new InitEnvironment(_example, null, "1.2.3", (_, _, _) => true, ImageUser.Fallback, _templates), SetupProbes.None);
        int exit = command.Run(["--out", _out, "--non-interactive", "--host-address", "10.0.0.35", "--host-name", "box", "--host-timezone", "Europe/Vienna", "--host-gid", "1000", "--used-ports", "22", .. args]);
        output = terminal.Output;
        return exit;
    }

    private Dictionary<string, byte[]> Snapshot() =>
        Directory.EnumerateFiles(_out, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);

    private sealed class FailingCopies(ISetupWriter inner) : ISetupWriter
    {
        public bool Exists(string path) => inner.Exists(path);

        public Result<IReadOnlyList<string>> Write(SetupFile file, bool overwrite) => inner.Write(file, overwrite);

        public Result<IReadOnlyList<string>> Copy(string source, string target, SetupFileOwner owner, UnixFileMode mode) =>
            source == "config/marshal.yaml" ? Result.Failure<IReadOnlyList<string>>(new Error("setup.io", "disk full")) : inner.Copy(source, target, owner, mode);

        public Result<bool> Delete(string path) => throw new InvalidOperationException("Nothing is deleted when the backup fails.");

        public Result<IReadOnlyList<string>> ShareTree(string folder) => inner.ShareTree(folder);
    }

    [Fact]
    public void AFileThatIsNotUtf8_IsBackedUpByteForByte()
    {
        Assert.Equal(0, Run(out string output));
        byte[] odd = [0xFF, 0xFE, 0x00, 0x41, 0xE9, 0x0A];
        File.WriteAllBytes(Path.Combine(_out, "config", "skills", "latin1.md"), odd);

        Assert.True(Run(out output, "--language", "de") == 0, output);

        string backup = Assert.Single(Directory.GetDirectories(Path.Combine(_out, "backups")));
        Assert.Equal(odd, File.ReadAllBytes(Path.Combine(backup, "config", "skills", "latin1.md")));
    }

    [Fact]
    public void WhenTheBackupFails_NothingIsChanged_AndTheCommandFails()
    {
        Assert.Equal(0, Run(out _));
        ExistingInstall existing = SetupStateReader.Read(_out).Value;
        SetupDraft updated = SetupStateReader.Read(_out).Value.Draft;
        updated.Language = "de";
        Dictionary<string, byte[]> before = Snapshot();
        var writer = new FailingCopies(new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => true, 1000));
        var applier = new SetupChange(new YamlTextPatcher(), writer, _out, _example, _templates, () => DateTime.UnixEpoch);

        Result<SetupChangeResult> result = applier.Apply(existing, updated);

        Assert.True(result.IsFailure);
        Assert.Contains("Nothing was changed", result.Error.Message, StringComparison.Ordinal);
        Assert.Equal(before.Keys.Order(), Snapshot().Keys.Where(path => !path.Contains("/backups/", StringComparison.Ordinal)).Order());
        Assert.Equal(File.ReadAllBytes(Path.Combine(_out, "config", "marshal.yaml")), before[Path.Combine(_out, "config", "marshal.yaml")]);
    }

    [Fact]
    public void WhenTheBackupFolderCannotBeMade_TheCommandExitsWithOne_AndChangesNothing()
    {
        Assert.Equal(0, Run(out _));
        File.WriteAllText(Path.Combine(_out, "backups"), "in the way");
        Dictionary<string, byte[]> before = Snapshot();

        int exit = Run(out string output, "--language", "de");

        Assert.Equal(1, exit);
        Assert.Contains("Nothing was changed", output, StringComparison.Ordinal);
        Assert.Equal(before.Keys.Order(), Snapshot().Keys.Order());
        foreach ((string path, byte[] bytes) in before)
            Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    [Fact]
    public void TwoBackupsInOneSecond_KeepBoth()
    {
        Assert.Equal(0, Run(out _));
        var backup = new InstallBackup(new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => true, 1000), _out, () => DateTime.UnixEpoch);

        string first = backup.Create(["compose.yaml"]).Value;
        string second = backup.Create(["compose.yaml"]).Value;

        Assert.Equal("backups/19700101-000000", first);
        Assert.Equal("backups/19700101-000000-2", second);
        Assert.True(File.Exists(Path.Combine(_out, first, "compose.yaml")));
        Assert.True(File.Exists(Path.Combine(_out, second, "compose.yaml")));
    }

    [Fact]
    public void ASecretThatIsBackedUp_StaysPrivate()
    {
        Assert.Equal(0, Run(out _, "--provider", "anthropic", "--secret", $"anthropic_key=@{WriteKey()}"));
        var backup = new InstallBackup(new FileSetupWriter(_out, null, ImageUser.Fallback, (_, _, _) => true, 1000), _out, () => DateTime.UnixEpoch);

        string folder = backup.Create(["secrets/anthropic_key"]).Value;

        UnixFileMode mode = File.GetUnixFileMode(Path.Combine(_out, folder, "secrets", "anthropic_key"));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);
    }

    private string WriteKey()
    {
        string path = Path.Combine(_root, "key.txt");
        File.WriteAllText(path, "sk-ant-test\n");
        return path;
    }
}
