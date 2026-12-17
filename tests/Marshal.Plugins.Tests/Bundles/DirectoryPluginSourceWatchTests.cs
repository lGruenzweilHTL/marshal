using Marshal.Core.Configuration;
using Marshal.Plugins.Bundles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Plugins.Tests.Bundles;

/// <summary>
/// File events get lost: for folders created in quick succession (a plugin copied in) and on some mounts. The source then
/// notices the change on its own.
/// </summary>
public sealed class DirectoryPluginSourceWatchTests : IDisposable
{
    private readonly TemporaryDirectory _config = new();
    private readonly FakeTimeProvider _time = new();
    private int _changes;

    public void Dispose() => _config.Dispose();

    [Fact]
    public void PluginCopiedInWithoutEvents_Reported()
    {
        using IDisposable subscription = Subscribe();

        _config.Write("plugins/sunshade/plugin.yaml", "id: sunshade\n");
        Assert.Equal(1, ChangesAfterACheck());

        _config.Write("plugins/sunshade/skills/shade-advice/SKILL.md", "# Advice\n");
        Assert.Equal(2, ChangesAfterACheck());
    }

    [Fact]
    public void FileChangedOrDeletedWithoutEvents_Reported()
    {
        _config.Write("plugins/sunshade/plugin.yaml", "id: sunshade\n");
        using IDisposable subscription = Subscribe();

        _config.Write("plugins/sunshade/plugin.yaml", "id: sunshade # changed\n");
        Assert.Equal(1, ChangesAfterACheck());

        File.Delete(Path.Combine(_config.Path, "plugins/sunshade/plugin.yaml"));
        Assert.Equal(2, ChangesAfterACheck());
    }

    [Fact]
    public void NothingChanged_NotReported_AndSilentAfterDispose()
    {
        _config.Write("plugins/sunshade/plugin.yaml", "id: sunshade\n");
        IDisposable subscription = Subscribe();
        Assert.Equal(0, ChangesAfterACheck());

        subscription.Dispose();
        _config.Write("plugins/sunshade/plugin.js", "export {};\n");
        Assert.Equal(0, ChangesAfterACheck());
    }

    [Fact]
    public void Link_IsNotFollowed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Links need extra rights on Windows.");
        using var outside = new TemporaryDirectory();
        outside.Write("notes.txt", "a");
        _config.Write("plugins/sunshade/plugin.yaml", "id: sunshade\n");
        Directory.CreateSymbolicLink(Path.Combine(_config.Path, "plugins/sunshade/outside"), outside.Path);
        using IDisposable subscription = Subscribe();

        outside.Write("more.txt", "b");

        Assert.Equal(0, ChangesAfterACheck());
    }

    private IDisposable Subscribe() =>
        new DirectoryPluginSource(Path.Combine(_config.Path, "plugins"), new ConfigSecretScanner(), new SilentWatcher(), _time).OnChange(() => _changes++);

    private int ChangesAfterACheck()
    {
        _time.Advance(DirectoryPluginSource.CheckInterval);
        return _changes;
    }

    private sealed class SilentWatcher : IConfigWatcher
    {
        public IChangeToken Watch(string filter) => NullChangeToken.Singleton;
    }
}
