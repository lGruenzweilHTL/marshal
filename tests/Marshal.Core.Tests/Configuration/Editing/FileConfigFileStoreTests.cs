using System.Security.Cryptography;
using System.Runtime.Versioning;
using System.Text;
using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Tests.Configuration.Editing;

[UnsupportedOSPlatform("windows")]
public sealed class FileConfigFileStoreTests : IDisposable
{
    private readonly string _base = Directory.CreateTempSubdirectory("marshal-store-").FullName;
    private readonly string _root;

    public FileConfigFileStoreTests()
    {
        _root = Path.Combine(_base, "config");
        Directory.CreateDirectory(_root);
    }

    private FileConfigFileStore Store => new(_root, []);

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("../outside.yaml")]
    [InlineData("mcp/../../outside.yaml")]
    [InlineData("skills/../../data/marshal.db")]
    [InlineData("/etc/passwd")]
    [InlineData("")]
    [InlineData("a\\b.yaml")]
    [InlineData(".hidden.yaml")]
    public async Task Read_UnsafePath_IsRefused(string path)
    {
        Result<ConfigFileContent> result = await Store.ReadAsync(path, Cancel);

        Assert.Equal(ConfigFileErrors.InvalidPath, result.Error.Code);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public async Task Write_UnsafePath_WritesNothing()
    {
        Result<string> result = await Store.WriteAsync("../escape.yaml", "a: 1\n", ConfigFileVersion.Absent, cancellationToken: Cancel);

        Assert.Equal(ConfigFileErrors.InvalidPath, result.Error.Code);
        Assert.False(File.Exists(Path.Combine(_base, "escape.yaml")));
    }

    [Fact]
    public async Task Read_SymlinkedDirectoryLeavingRoot_IsRefused()
    {
        string outside = Path.Combine(_base, "outside");
        Directory.CreateDirectory(outside);
        await File.WriteAllTextAsync(Path.Combine(outside, "secret.yaml"), "a: 1\n", Cancel);
        Directory.CreateSymbolicLink(Path.Combine(_root, "mcp"), outside);

        Result<ConfigFileContent> result = await Store.ReadAsync("mcp/secret.yaml", Cancel);

        Assert.Equal(ConfigFileErrors.InvalidPath, result.Error.Code);
    }

    [Fact]
    public async Task Write_SymlinkedFileLeavingRoot_IsRefusedAndTargetKept()
    {
        string target = Path.Combine(_base, "target.yaml");
        await File.WriteAllTextAsync(target, "keep\n", Cancel);
        File.CreateSymbolicLink(Path.Combine(_root, "risk.yaml"), target);

        Result<string> result = await Store.WriteAsync("risk.yaml", "new\n", ConfigFileVersion.Of(Bytes("keep\n")), cancellationToken: Cancel);

        Assert.Equal(ConfigFileErrors.InvalidPath, result.Error.Code);
        Assert.Equal("keep\n", await File.ReadAllTextAsync(target, Cancel));
    }

    [Fact]
    public async Task Read_SymlinkStayingInsideRoot_IsAllowed()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "real.yaml"), "a: 1\n", Cancel);
        File.CreateSymbolicLink(Path.Combine(_root, "risk.yaml"), Path.Combine(_root, "real.yaml"));

        Result<ConfigFileContent> result = await Store.ReadAsync("risk.yaml", Cancel);

        Assert.Equal("a: 1\n", result.Value.Text);
    }

    [Fact]
    public async Task Read_ExistingFile_VersionIsLowercaseSha256OfBytes()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "risk.yaml"), "rules: []\n", Cancel);

        ConfigFileContent content = (await Store.ReadAsync("risk.yaml", Cancel)).Value;

        Assert.Equal(Convert.ToHexString(SHA256.HashData(Bytes("rules: []\n"))).ToLowerInvariant(), content.Version);
        Assert.Equal("rules: []\n", content.Text);
        Assert.True(content.Exists);
    }

    [Fact]
    public async Task Read_MissingFile_HasTheAbsentVersion()
    {
        ConfigFileContent content = (await Store.ReadAsync("risk.yaml", Cancel)).Value;

        Assert.False(content.Exists);
        Assert.Null(content.Text);
        Assert.Equal(ConfigFileVersion.Absent, content.Version);
        Assert.Equal("absent", ConfigFileVersion.Absent);
    }

    [Fact]
    public async Task Write_StaleVersion_FailsWithConflictAndKeepsFile()
    {
        string path = Path.Combine(_root, "risk.yaml");
        await File.WriteAllTextAsync(path, "old\n", Cancel);

        Result<string> result = await Store.WriteAsync("risk.yaml", "new\n", ConfigFileVersion.Of(Bytes("older\n")), cancellationToken: Cancel);

        Assert.Equal(ConfigFileErrors.Conflict, result.Error.Code);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        Assert.Equal("old\n", await File.ReadAllTextAsync(path, Cancel));
    }

    [Fact]
    public async Task Write_CreateWhenFileExists_FailsWithConflict()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "risk.yaml"), "old\n", Cancel);

        Result<string> result = await Store.WriteAsync("risk.yaml", "new\n", ConfigFileVersion.Absent, cancellationToken: Cancel);

        Assert.Equal(ConfigFileErrors.Conflict, result.Error.Code);
    }

    [Fact]
    public async Task Write_NewFileInNewDirectory_CreatesItAndReturnsItsVersion()
    {
        Result<string> result = await Store.WriteAsync("skills/rss/SKILL.md", "hi\n", ConfigFileVersion.Absent, cancellationToken: Cancel);

        Assert.Equal(ConfigFileVersion.Of(Bytes("hi\n")), result.Value);
        Assert.Equal("hi\n", await File.ReadAllTextAsync(Path.Combine(_root, "skills", "rss", "SKILL.md"), Cancel));
    }

    [Fact]
    public async Task Write_CurrentVersion_ReplacesContentAndKeepsFileMode()
    {
        string path = Path.Combine(_root, "satellites.yaml");
        await File.WriteAllTextAsync(path, "old\n", Cancel);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);

        Result<string> result = await Store.WriteAsync("satellites.yaml", "new\n", ConfigFileVersion.Of(Bytes("old\n")), cancellationToken: Cancel);

        Assert.True(result.IsSuccess);
        Assert.Equal("new\n", await File.ReadAllTextAsync(path, Cancel));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite, File.GetUnixFileMode(path));
    }

    private const UnixFileMode GroupWritableFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupWrite
        | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute | UnixFileMode.SetGroup;

    private const UnixFileMode GroupWritableFile = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead;

    [Fact]
    public async Task Write_NewFile_InAGroupWritableFolder_IsGroupWritableToo()
    {
        File.SetUnixFileMode(_root, GroupWritableFolder);

        Result<string> result = await Store.WriteAsync("satellites.yaml", "x: 1\n", ConfigFileVersion.Absent, cancellationToken: Cancel);

        Assert.True(result.IsSuccess);
        Assert.Equal(GroupWritableFile, File.GetUnixFileMode(Path.Combine(_root, "satellites.yaml")));
    }

    [Fact]
    public async Task Write_NewFile_InAPrivateFolder_KeepsTheDefaultMode()
    {
        File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute);
        string plain = Path.Combine(_root, "plain.txt");
        File.WriteAllText(plain, "x");

        await Store.WriteAsync("satellites.yaml", "x: 1\n", ConfigFileVersion.Absent, cancellationToken: Cancel);

        // Whatever the umask gives a new file: nothing is added.
        Assert.Equal(File.GetUnixFileMode(plain), File.GetUnixFileMode(Path.Combine(_root, "satellites.yaml")));
    }

    [Fact]
    public async Task Write_NewSubfolders_GetTheModeOfTheirParent()
    {
        File.SetUnixFileMode(_root, GroupWritableFolder);

        await Store.WriteAsync("skills/rss/SKILL.md", "hi\n", ConfigFileVersion.Absent, cancellationToken: Cancel);

        Assert.Equal(GroupWritableFolder, File.GetUnixFileMode(Path.Combine(_root, "skills")));
        Assert.Equal(GroupWritableFolder, File.GetUnixFileMode(Path.Combine(_root, "skills", "rss")));
        Assert.Equal(GroupWritableFile, File.GetUnixFileMode(Path.Combine(_root, "skills", "rss", "SKILL.md")));
    }

    [Fact]
    public async Task Write_ReplacingAFile_KeepsItsGroupAndMode_InAFolderOfAnotherGroup()
    {
        // The config folder of an install: the host user owns it, Marshal's group 1654 can write. Any group other than the
        // user's own stands in for 1654 here.
        string? group = SecondaryGroup();
        Assert.SkipWhen(group is null, "The user has no group besides its own; the group cannot be told apart.");

        Run("chgrp", group!, _root);
        File.SetUnixFileMode(_root, GroupWritableFolder);
        string path = Path.Combine(_root, "marshal.yaml");
        await File.WriteAllTextAsync(path, "old\n", Cancel);
        Run("chgrp", group!, path);
        File.SetUnixFileMode(path, GroupWritableFile);

        Result<string> result = await Store.WriteAsync("marshal.yaml", "new\n", ConfigFileVersion.Of(Bytes("old\n")), cancellationToken: Cancel);

        Assert.True(result.IsSuccess);
        Assert.Equal(group, Run("stat", "-c", "%g", path));
        Assert.Equal(GroupWritableFile, File.GetUnixFileMode(path));
        Assert.Equal("new\n", await File.ReadAllTextAsync(path, Cancel));
    }

    private static string? SecondaryGroup()
    {
        string primary = Run("id", "-g");
        return Run("id", "-G").Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(group => group != primary && group != "0");
    }

    private static string Run(params string[] command)
    {
        var start = new System.Diagnostics.ProcessStartInfo(command[0]) { RedirectStandardOutput = true };
        foreach (string argument in command.Skip(1))
            start.ArgumentList.Add(argument);
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }

    [Fact]
    public async Task Write_IoFailure_ReportsCauseWithoutPathAndLeavesNoTemp()
    {
        File.WriteAllText(Path.Combine(_root, "a.yaml"), "x: 1\n");
        string version = (await Store.ReadAsync("a.yaml", Cancel)).Value.Version;

        // The file turns into a directory between the version check and the replace.
        Result<string> result = await Store.WriteAsync("a.yaml", "x: 2\n", version, (_, _) =>
        {
            File.Delete(Path.Combine(_root, "a.yaml"));
            Directory.CreateDirectory(Path.Combine(_root, "a.yaml"));
            return Task.FromResult(Result.Success());
        }, Cancel);

        Assert.Equal(ConfigFileErrors.Io, result.Error.Code);
        Assert.Contains("directory", result.Error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_root, result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_root, ".*.tmp"));
    }

    [Fact]
    public async Task Write_LeavesNoTempFileBehind()
    {
        string path = Path.Combine(_root, "risk.yaml");
        await File.WriteAllTextAsync(path, "old\n", Cancel);
        FileConfigFileStore store = Store;

        await store.WriteAsync("risk.yaml", "new\n", ConfigFileVersion.Of(Bytes("old\n")), cancellationToken: Cancel);
        await store.WriteAsync("mcp/ha.yaml", "id: ha\n", ConfigFileVersion.Absent, cancellationToken: Cancel);
        await store.WriteAsync("risk.yaml", "x\n", "stale", cancellationToken: Cancel);

        Assert.Empty(Directory.EnumerateFiles(_root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Write_CallsBeforeReplaceWithOldContent_AndAbortsWhenItFails()
    {
        string path = Path.Combine(_root, "risk.yaml");
        await File.WriteAllTextAsync(path, "old\n", Cancel);
        string? seen = null;

        Result<string> failed = await Store.WriteAsync(
            "risk.yaml",
            "new\n",
            ConfigFileVersion.Of(Bytes("old\n")),
            (old, _) =>
            {
                seen = old.Text;
                return Task.FromResult(Result.Failure(new Error("config.history", "no space", ErrorType.Failure)));
            },
            Cancel);

        Assert.Equal("old\n", seen);
        Assert.Equal("config.history", failed.Error.Code);
        Assert.Equal("old\n", await File.ReadAllTextAsync(path, Cancel));
    }

    [Fact]
    public async Task Write_ConcurrentWritersWithSameVersion_OnlyOneWins()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "risk.yaml"), "old\n", Cancel);
        FileConfigFileStore store = Store;
        string version = ConfigFileVersion.Of(Bytes("old\n"));

        Result<string>[] results = await Task.WhenAll(Enumerable.Range(0, 8).Select(index =>
            store.WriteAsync("risk.yaml", $"new{index}\n", version, cancellationToken: Cancel)));

        Assert.Equal(1, results.Count(result => result.IsSuccess));
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal(ConfigFileErrors.Conflict, result.Error.Code));
    }

    [Fact]
    public async Task Delete_CurrentVersion_RemovesFile()
    {
        string path = Path.Combine(_root, "mcp", "ha.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "id: ha\n", Cancel);

        Result result = await Store.DeleteAsync("mcp/ha.yaml", ConfigFileVersion.Of(Bytes("id: ha\n")), cancellationToken: Cancel);

        Assert.True(result.IsSuccess);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Delete_StaleVersion_ConflictsAndKeepsFile()
    {
        string path = Path.Combine(_root, "risk.yaml");
        await File.WriteAllTextAsync(path, "x\n", Cancel);

        Result result = await Store.DeleteAsync("risk.yaml", "stale", cancellationToken: Cancel);

        Assert.Equal(ConfigFileErrors.Conflict, result.Error.Code);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task Delete_MissingFile_IsNotFound()
    {
        Result result = await Store.DeleteAsync("risk.yaml", ConfigFileVersion.Absent, cancellationToken: Cancel);

        Assert.Equal(ErrorType.NotFound, result.Error.Type);
    }

    [Fact]
    public async Task Delete_WithFolder_RemovesTheWholeSkillFolder()
    {
        string folder = Path.Combine(_root, "skills", "rss");
        Directory.CreateDirectory(Path.Combine(folder, "refs"));
        await File.WriteAllTextAsync(Path.Combine(folder, "SKILL.md"), "s\n", Cancel);
        await File.WriteAllTextAsync(Path.Combine(folder, "refs", "a.md"), "a\n", Cancel);

        Result result = await Store.DeleteAsync("skills/rss/SKILL.md", ConfigFileVersion.Of(Bytes("s\n")), deleteFolder: true, cancellationToken: Cancel);

        Assert.True(result.IsSuccess);
        Assert.False(Directory.Exists(folder));
        Assert.True(Directory.Exists(Path.Combine(_root, "skills")));
    }

    [Fact]
    public void IsWritable_WritableDirectory_IsTrueAndLeavesNothing()
    {
        Assert.True(Store.IsWritable());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void IsWritable_ReadOnlyDirectory_IsFalse()
    {
        if (Environment.UserName == "root")
            return; // root ignores directory modes

        File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Assert.False(Store.IsWritable());
        }
        finally
        {
            File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void IsWritable_MissingDirectory_IsFalse()
    {
        Assert.False(new FileConfigFileStore(Path.Combine(_base, "nope"), []).IsWritable());
    }

    [Fact]
    public async Task Write_ReadOnlyDirectory_FailsWithReadOnly()
    {
        if (Environment.UserName == "root")
            return;

        File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            Result<string> result = await Store.WriteAsync("risk.yaml", "x\n", ConfigFileVersion.Absent, cancellationToken: Cancel);

            Assert.Equal(ConfigFileErrors.ReadOnly, result.Error.Code);
        }
        finally
        {
            File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task List_ReturnsOnlyFilesOfAKind_Sorted_WithoutTempAndHiddenFiles()
    {
        Directory.CreateDirectory(Path.Combine(_root, "skills", "rss"));
        Directory.CreateDirectory(Path.Combine(_root, "tasks"));
        foreach (string file in new[] { "risk.yaml", "marshal.yaml", "skills/rss/SKILL.md", "tasks/briefing.yaml", ".risk.yaml.abc.tmp", "notes.txt" })
            await File.WriteAllTextAsync(Path.Combine(_root, file), "x\n", Cancel);

        var store = new FileConfigFileStore(_root, [new SuffixKind("risk", "risk.yaml"), new SuffixKind("marshal", "marshal.yaml"), new SuffixKind("skill", "skills/rss/SKILL.md")]);

        IReadOnlyList<ConfigFileEntry> entries = await store.ListAsync(Cancel);

        Assert.Equal(["marshal.yaml", "risk.yaml", "skills/rss/SKILL.md"], entries.Select(entry => entry.Path));
        Assert.Equal(["marshal", "risk", "skill"], entries.Select(entry => entry.Kind));
        Assert.All(entries, entry => Assert.Equal(ConfigFileVersion.Of(Bytes("x\n")), entry.Version));
    }

    public void Dispose()
    {
        File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.Delete(_base, recursive: true);
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private sealed class SuffixKind(string name, string path) : IConfigFileKind
    {
        public string Name => name;

        public bool RequiresRestart => false;

        public bool Matches(string relativePath) => relativePath == path;

        public ConfigValidationError? ValidateName(string relativePath) => null;

        public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text) => [];

        public Result Reload(string relativePath) => Result.Success();
    }
}
