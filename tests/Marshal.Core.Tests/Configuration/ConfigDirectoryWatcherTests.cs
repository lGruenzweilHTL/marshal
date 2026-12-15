using Marshal.Core.Configuration;
using Microsoft.Extensions.Primitives;

namespace Marshal.Core.Tests.Configuration;

public sealed class ConfigDirectoryWatcherTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-watch-").FullName;

    [Fact]
    public async Task Watch_FileAddedInSubdirectory_Fires()
    {
        Directory.CreateDirectory(Path.Combine(_root, "mcp"));
        using var watcher = new ConfigDirectoryWatcher(_root);
        var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        IChangeToken token = watcher.Watch("mcp/*.yaml");
        using IDisposable registration = token.RegisterChangeCallback(_ => fired.TrySetResult(), null);

        await File.WriteAllTextAsync(Path.Combine(_root, "mcp", "ha.yaml"), "id: ha\n", TestContext.Current.CancellationToken);

        await fired.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("risk.yaml", "*.yaml")]
    [InlineData("mcp/ha.yaml", "mcp/*.yaml")]
    [InlineData("templates/garden.md", "templates/*.md")]
    public async Task Watch_RenameOverWrite_NoChangeNeeded_Fires(string file, string filter)
    {
        string target = Path.Combine(_root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllTextAsync(target, "old\n", TestContext.Current.CancellationToken);
        using var watcher = new ConfigDirectoryWatcher(_root);
        var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable registration = watcher.Watch(filter).RegisterChangeCallback(_ => fired.TrySetResult(), null);

        string temp = Path.Combine(Path.GetDirectoryName(target)!, $".{Path.GetFileName(file)}.{Guid.NewGuid():N}.tmp");
        await File.WriteAllTextAsync(temp, "new\n", TestContext.Current.CancellationToken);
        File.Move(temp, target, overwrite: true);

        await fired.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("*.yaml")]
    [InlineData("*.md")]
    public async Task Watch_TempFileAlone_DoesNotFire(string filter)
    {
        using var watcher = new ConfigDirectoryWatcher(_root);
        var fired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable registration = watcher.Watch(filter).RegisterChangeCallback(_ => fired.TrySetResult(), null);

        await File.WriteAllTextAsync(Path.Combine(_root, $".risk.yaml.{Guid.NewGuid():N}.tmp"), "new\n", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<TimeoutException>(() => fired.Task.WaitAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Watch_MissingDirectory_NeverFires()
    {
        using var watcher = new ConfigDirectoryWatcher(Path.Combine(_root, "missing"));

        Assert.False(watcher.Watch("*.yaml").ActiveChangeCallbacks);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
