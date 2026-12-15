using Marshal.Abstractions;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Core.Tests.Configuration.Editing;

public sealed class FileConfigHistoryTests : IDisposable
{
    private readonly string _base = Directory.CreateTempSubdirectory("marshal-history-").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
    private readonly string _config;
    private readonly string _history;

    public FileConfigHistoryTests()
    {
        _config = Path.Combine(_base, "config");
        _history = Path.Combine(_base, "data", "config-history");
        Directory.CreateDirectory(_config);
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Copy_File_KeepsContentAndListsIt()
    {
        await File.WriteAllTextAsync(Path.Combine(_config, "risk.yaml"), "v1\n", Cancel);
        FileConfigHistory history = Create();

        ConfigHistoryEntry? entry = (await history.CopyAsync("risk.yaml", Cancel)).Value;

        Assert.NotNull(entry);
        Assert.False(entry.IsFolder);
        Assert.Equal(_time.GetUtcNow(), entry.CreatedAt);
        ConfigHistorySnapshot snapshot = (await history.ReadAsync("risk.yaml", entry.Id, Cancel)).Value;
        Assert.Equal("v1\n", Assert.Single(snapshot.Files).Value);
        Assert.Equal(entry.Id, Assert.Single((await history.ListAsync("risk.yaml", Cancel)).Value).Id);
    }

    [Fact]
    public async Task Copy_MissingFile_ReturnsNullAndKeepsNothing()
    {
        FileConfigHistory history = Create();

        Assert.Null((await history.CopyAsync("risk.yaml", Cancel)).Value);
        Assert.Empty((await history.ListAsync("risk.yaml", Cancel)).Value);
    }

    [Fact]
    public async Task List_IsNewestFirst()
    {
        string path = Path.Combine(_config, "risk.yaml");
        FileConfigHistory history = Create();
        var ids = new List<string>();
        foreach (string text in new[] { "a\n", "b\n", "c\n" })
        {
            await File.WriteAllTextAsync(path, text, Cancel);
            ids.Add((await history.CopyAsync("risk.yaml", Cancel)).Value!.Id);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        IReadOnlyList<ConfigHistoryEntry> entries = (await history.ListAsync("risk.yaml", Cancel)).Value;

        Assert.Equal(Enumerable.Reverse(ids), entries.Select(entry => entry.Id));
    }

    [Fact]
    public async Task List_SameInstantTwice_KeepsBothAndOrdersLaterFirst()
    {
        string path = Path.Combine(_config, "risk.yaml");
        FileConfigHistory history = Create();
        await File.WriteAllTextAsync(path, "a\n", Cancel);
        string first = (await history.CopyAsync("risk.yaml", Cancel)).Value!.Id;
        await File.WriteAllTextAsync(path, "b\n", Cancel);
        string second = (await history.CopyAsync("risk.yaml", Cancel)).Value!.Id;

        Assert.Equal([second, first], (await history.ListAsync("risk.yaml", Cancel)).Value.Select(entry => entry.Id));
    }

    [Fact]
    public async Task Copy_BeyondLimit_PrunesOldest()
    {
        string path = Path.Combine(_config, "risk.yaml");
        FileConfigHistory history = Create(limit: 3);
        for (int index = 0; index < 5; index++)
        {
            await File.WriteAllTextAsync(path, $"v{index}\n", Cancel);
            await history.CopyAsync("risk.yaml", Cancel);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        IReadOnlyList<ConfigHistoryEntry> entries = (await history.ListAsync("risk.yaml", Cancel)).Value;

        Assert.Equal(3, entries.Count);
        Assert.Equal(["v4\n", "v3\n", "v2\n"], await Task.WhenAll(entries.Select(async entry => (await history.ReadAsync("risk.yaml", entry.Id, Cancel)).Value.Files.Single().Value)));
    }

    [Fact]
    public async Task Copy_PruningOneFile_LeavesOtherFilesAlone()
    {
        Directory.CreateDirectory(Path.Combine(_config, "mcp"));
        await File.WriteAllTextAsync(Path.Combine(_config, "risk.yaml"), "r\n", Cancel);
        await File.WriteAllTextAsync(Path.Combine(_config, "mcp", "risk.yaml"), "m\n", Cancel);
        FileConfigHistory history = Create(limit: 1);
        await history.CopyAsync("mcp/risk.yaml", Cancel);
        _time.Advance(TimeSpan.FromSeconds(1));
        await history.CopyAsync("risk.yaml", Cancel);
        _time.Advance(TimeSpan.FromSeconds(1));
        await history.CopyAsync("risk.yaml", Cancel);

        Assert.Single((await history.ListAsync("mcp/risk.yaml", Cancel)).Value);
        Assert.Single((await history.ListAsync("risk.yaml", Cancel)).Value);
    }

    [Fact]
    public async Task Copy_SkillFolder_CopiesAllFilesRecursively()
    {
        string folder = Path.Combine(_config, "skills", "rss");
        Directory.CreateDirectory(Path.Combine(folder, "refs"));
        await File.WriteAllTextAsync(Path.Combine(folder, "SKILL.md"), "skill\n", Cancel);
        await File.WriteAllTextAsync(Path.Combine(folder, "refs", "a.md"), "ref\n", Cancel);
        FileConfigHistory history = Create();

        ConfigHistoryEntry entry = (await history.CopyAsync("skills/rss", Cancel)).Value!;

        Assert.True(entry.IsFolder);
        await File.WriteAllTextAsync(Path.Combine(folder, "SKILL.md"), "changed\n", Cancel);
        ConfigHistorySnapshot snapshot = (await history.ReadAsync("skills/rss", entry.Id, Cancel)).Value;
        Assert.Equal(["SKILL.md", "refs/a.md"], snapshot.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("skill\n", snapshot.Files["SKILL.md"]);
        Assert.Equal("ref\n", snapshot.Files["refs/a.md"]);
    }

    [Fact]
    public async Task Copy_FolderHistoryAndFileHistory_AreSeparate()
    {
        string folder = Path.Combine(_config, "skills", "rss");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "SKILL.md"), "s\n", Cancel);
        FileConfigHistory history = Create();

        await history.CopyAsync("skills/rss", Cancel);

        Assert.Single((await history.ListAsync("skills/rss", Cancel)).Value);
        Assert.Empty((await history.ListAsync("skills/rss/SKILL.md", Cancel)).Value);
    }

    [Fact]
    public async Task Read_UnknownOrMalformedId_IsNotFound()
    {
        FileConfigHistory history = Create();

        Assert.Equal(ErrorType.NotFound, (await history.ReadAsync("risk.yaml", "nope", Cancel)).Error.Type);
        Assert.Equal(ErrorType.NotFound, (await history.ReadAsync("risk.yaml", "../../../etc", Cancel)).Error.Type);
    }

    [Fact]
    public async Task Copy_UnsafePath_IsRefused()
    {
        FileConfigHistory history = Create();

        Assert.Equal(ConfigFileErrors.InvalidPath, (await history.CopyAsync("../risk.yaml", Cancel)).Error.Code);
        Assert.Equal(ConfigFileErrors.InvalidPath, (await history.ListAsync("../risk.yaml", Cancel)).Error.Code);
    }

    [Fact]
    public async Task Copy_HistoryDirectoryIsOutsideConfig()
    {
        await File.WriteAllTextAsync(Path.Combine(_config, "risk.yaml"), "x\n", Cancel);

        await Create().CopyAsync("risk.yaml", Cancel);

        Assert.True(Directory.Exists(_history));
        Assert.Equal(["risk.yaml"], Directory.EnumerateFileSystemEntries(_config).Select(Path.GetFileName));
    }

    [Fact]
    public void ConfigEditingOptions_Default_Is50() => Assert.Equal(50, new ConfigEditingOptions().HistoryLimit);

    public void Dispose() => Directory.Delete(_base, recursive: true);

    private FileConfigHistory Create(int limit = 50) => new(
        new FileConfigFileStore(_config, []),
        _history,
        Options.Create(new ConfigEditingOptions { HistoryLimit = limit }),
        _time);
}
