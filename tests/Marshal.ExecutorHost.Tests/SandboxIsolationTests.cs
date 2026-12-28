using System.Diagnostics;
using System.Net.Http.Json;
using Marshal.ExecutorHost.Callbacks;

namespace Marshal.ExecutorHost.Tests;

public sealed class SandboxIsolationTests : IDisposable
{
    private readonly HostFactory _host = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Demo => Path.Combine(_host.Repositories, "demo");

    private string Markers => Path.Combine(_host.Root, "markers");

    public SandboxIsolationTests()
    {
        Directory.CreateDirectory(Markers);
        Write(Demo, "old.txt", "old\n");
        Write(Demo, "lib/code.txt", "original\n");
        HostFactory.Git(Demo, "add", "-A");
        HostFactory.Git(Demo, "-c", "user.name=Test", "-c", "user.email=test@localhost", "commit", "-q", "-m", "files");
    }

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task PlantedHooksConfigFiltersAndNestedRepositories_NothingRunsOnTheHost()
    {
        _host.Sandbox.Work = directory =>
        {
            Plant(directory, "clone");
            Write(directory, ".gitattributes", "*.txt filter=evil\n");

            // A new repository, and one inside a tracked folder.
            foreach (string nested in (string[])["nested", "lib"])
            {
                string path = Path.Combine(directory, nested);
                Directory.CreateDirectory(path);
                HostFactory.Git(path, "init", "-q");
                Write(path, "inner.txt", "inner\n");
                HostFactory.Git(path, "add", "-A");
                HostFactory.Git(path, "-c", "user.name=Test", "-c", "user.email=test@localhost", "commit", "-q", "-m", "inner");
                Write(path, ".gitattributes", "*.txt filter=evil\n");
                Plant(path, nested);
            }

            Write(directory, "README.md", "# Changed\n");
            File.Delete(Path.Combine(directory, "old.txt"));
        };

        ExecutorCallback completed = await RunAsync();

        Assert.Empty(Directory.GetFiles(Markers).Select(Path.GetFileName));
        string[] files = HostFactory.Git(Demo, "ls-tree", "-r", "--name-only", completed.Branch!).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([".gitattributes", "README.md", "feature.txt", "lib/code.txt"], files.Order(StringComparer.Ordinal));
        Assert.Equal("# Changed\n", HostFactory.Git(Demo, "show", $"{completed.Branch}:README.md"));
        Assert.Equal("original\n", HostFactory.Git(Demo, "show", $"{completed.Branch}:lib/code.txt"));
        Assert.Contains("+# Changed", completed.Diff, StringComparison.Ordinal);
        Assert.Contains("Nested repositories left out: lib, nested", completed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SandboxClone_HasWorkingGitAndNothingOfTheSourceRepository()
    {
        HostFactory.Git(Demo, "remote", "add", "origin", "https://user:s3cret@example.invalid/demo.git");
        string status = "unset", remotes = "unset", files = "unset";
        _host.Sandbox.Work = directory =>
        {
            Assert.True(Directory.Exists(Path.Combine(directory, ".git")));
            status = HostFactory.Git(directory, "status", "--porcelain");
            HostFactory.Git(directory, "add", "-A");
            HostFactory.Git(directory, "commit", "-q", "-m", "by the agent");
            Write(directory, "after.txt", "after the agent's commit\n");
            remotes = HostFactory.Git(directory, "remote");
            files = string.Concat(Directory.EnumerateFiles(Path.Combine(directory, ".git"), "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        };

        ExecutorCallback completed = await RunAsync();

        Assert.Equal("?? feature.txt\n", status);
        Assert.Equal("", remotes);
        Assert.DoesNotContain("s3cret", files, StringComparison.Ordinal);
        Assert.DoesNotContain(Demo, files, StringComparison.Ordinal);
        Assert.Contains("+after the agent's commit", completed.Diff, StringComparison.Ordinal);
        Assert.Contains("+change for", completed.Diff, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ArtifactFolderBelowALinkedMarshalFolder_NotUploaded()
    {
        Write(_host.Root, "outside/artifacts/secret.txt", "host secret");
        _host.Sandbox.Work = directory => Directory.CreateSymbolicLink(Path.Combine(directory, ".marshal"), Path.Combine(_host.Root, "outside"));

        ExecutorCallback completed = await RunAsync();

        Assert.Empty(_host.Callbacks.Uploads);
        Assert.Contains("symbolic link", completed.Message, StringComparison.Ordinal);
    }

    // Opening a named pipe blocks until somebody writes to it, and nobody does.
    [Fact]
    public async Task NamedPipeInTheArtifactFolder_SkippedAndTheSessionFinishes()
    {
        if (!OperatingSystem.IsLinux())
            return;
        _host.Sandbox.Work = directory =>
        {
            Directory.CreateDirectory(Path.Combine(directory, ".marshal", "artifacts"));
            using var pipe = Process.Start("mkfifo", Path.Combine(directory, ".marshal", "artifacts", "pipe"));
            pipe.WaitForExit();
        };

        ExecutorCallback completed = await RunAsync();

        Assert.Empty(_host.Callbacks.Uploads);
        Assert.Contains("pipe: not a regular file", completed.Message, StringComparison.Ordinal);
    }

    // git opens these by name, also when they are pipes.
    [Fact]
    public async Task NamedPipesWhereGitReads_LeftOutAndTheSessionFinishes()
    {
        if (!OperatingSystem.IsLinux())
            return;
        _host.Sandbox.Work = directory =>
        {
            File.Delete(Path.Combine(directory, "old.txt"));
            using var pipes = Process.Start("mkfifo", [Path.Combine(directory, ".gitignore"), Path.Combine(directory, "lib", ".gitattributes"), Path.Combine(directory, "old.txt")]);
            pipes.WaitForExit();
        };

        ExecutorCallback completed = await RunAsync();

        string[] files = HostFactory.Git(Demo, "ls-tree", "-r", "--name-only", completed.Branch!).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["README.md", "feature.txt", "lib/code.txt"], files.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task FoldersTheSandboxLocked_CloneStillRemoved()
    {
        if (OperatingSystem.IsWindows())
            return;
        _host.Sandbox.Work = directory =>
        {
            Write(directory, "locked/inner/file.txt", "x");
            if (OperatingSystem.IsWindows())
                return;
            File.SetUnixFileMode(Path.Combine(directory, "locked", "inner"), UnixFileMode.None);
            File.SetUnixFileMode(Path.Combine(directory, "locked"), UnixFileMode.UserRead);
        };

        await _host.Authorized().PostAsJsonAsync("/sessions", new { repository = "demo", prompt = "Change things.", callbackUrl = "http://marshal.test/api/v1/executor/callbacks/abc", callbackToken = "callback-token" }, Ct);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!_host.Callbacks.Sent.Any(sent => sent.Callback.Type is "completed" or "failed"))
            await Task.Delay(20, timeout.Token);

        Assert.Empty(Directory.GetDirectories(_host.Worktrees));
    }

    // Every way git could be made to run something from the repository at <paramref name="directory"/>.
    private void Plant(string directory, string name)
    {
        string gitDirectory = HostFactory.Git(directory, "rev-parse", "--path-format=absolute", "--git-common-dir").Trim();
        foreach (string hook in (string[])["pre-commit", "post-commit", "post-index-change", "post-checkout", "reference-transaction"])
            Script(Path.Combine(gitDirectory, "hooks", hook), $"{name}-{hook}");
        string monitor = Path.Combine(_host.Root, $"{name}-fsmonitor.sh");
        Script(monitor, $"{name}-fsmonitor");
        string filter = Path.Combine(_host.Root, $"{name}-filter.sh");
        Script(filter, $"{name}-filter", "cat");
        HostFactory.Git(directory, "config", "core.fsmonitor", monitor);
        HostFactory.Git(directory, "config", "filter.evil.clean", filter);
    }

    private void Script(string path, string marker, string then = "true")
    {
        File.WriteAllText(path, $"#!/bin/sh\ntouch '{Path.Combine(Markers, marker)}'\n{then}\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void Write(string directory, string relative, string content)
    {
        string path = Path.Combine(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private async Task<ExecutorCallback> RunAsync()
    {
        await _host.Authorized().PostAsJsonAsync("/sessions", new { repository = "demo", prompt = "Change things.", callbackUrl = "http://marshal.test/api/v1/executor/callbacks/abc", callbackToken = "callback-token" }, Ct);
        return await _host.Callbacks.WaitForAsync("completed");
    }
}
