using Marshal.ExecutorHost.Sandbox;
using Microsoft.Extensions.Options;

namespace Marshal.ExecutorHost.Tests;

public sealed class DockerCliRuntimeTests
{
    [Fact]
    public void Arguments_SandboxedHeadlessClaudeInTheWorktree()
    {
        var options = new ExecutorHostOptions { Image = "marshal-claude", Network = "sandbox", EnvFile = "/run/secrets/sandbox.env", MaxTurns = 40, MaxBudgetUsd = 3m, MemoryLimitMb = 2048, PidsLimit = 256 };
        var run = new SandboxRun("marshal-exec-1", "/worktrees/1", "Fix the \"bug\"; rm -rf /");

        IReadOnlyList<string> arguments = DockerCliRuntime.Arguments(run, options, user: null);

        Assert.Equal(["create", "--rm", "--name", "marshal-exec-1", "--network", "sandbox", "--env-file", "/run/secrets/sandbox.env",
            "--cap-drop", "ALL", "--security-opt", "no-new-privileges", "--memory", "2048m", "--pids-limit", "256",
            "-v", "/worktrees/1:/worktrees/1", "-w", "/worktrees/1", "marshal-claude",
            "claude", "--bare", "-p", "Fix the \"bug\"; rm -rf /", "--output-format", "stream-json", "--verbose",
            "--permission-mode", "bypassPermissions", "--max-turns", "40", "--max-budget-usd", "3"], arguments);
        Assert.DoesNotContain(arguments, argument => argument.Contains("docker.sock", StringComparison.Ordinal));
    }

    [Fact]
    public void Arguments_Defaults_LimitMemoryAndProcesses()
    {
        IReadOnlyList<string> arguments = DockerCliRuntime.Arguments(new SandboxRun("n", "/w", "p"), new ExecutorHostOptions(), user: null);

        Assert.Contains("4096m", arguments);
        Assert.Equal("512", arguments[arguments.ToList().IndexOf("--pids-limit") + 1]);
    }

    // The clone belongs to the host's user, so the sandbox runs as that user; the image's own user could not write it.
    [Fact]
    public void Arguments_HostUser_SandboxRunsAsItWithAWritableHome()
    {
        var arguments = DockerCliRuntime.Arguments(new SandboxRun("n", "/w", "p"), new ExecutorHostOptions(), (1654, 1655)).ToList();

        Assert.Equal("1654:1655", arguments[arguments.IndexOf("--user") + 1]);
        Assert.Equal("HOME=/tmp", arguments[arguments.IndexOf("-e") + 1]);
        Assert.True(arguments.IndexOf("--user") < arguments.IndexOf(new ExecutorHostOptions().Image));
    }

    // Claude Code refuses to skip permissions as root: a root host keeps the image's user.
    [Fact]
    public void Arguments_RootHost_KeepsTheImagesUser()
    {
        IReadOnlyList<string> arguments = DockerCliRuntime.Arguments(new SandboxRun("n", "/w", "p"), new ExecutorHostOptions(), (0, 0));

        Assert.DoesNotContain("--user", arguments);
    }

    [Fact]
    public async Task Run_MuchErrorOutput_DoesNotBlock()
    {
        if (OperatingSystem.IsWindows())
            return;
        // A stand-in docker that writes more to stderr than a pipe holds before its output.
        DirectoryInfo directory = Directory.CreateTempSubdirectory("fake-docker-");
        string docker = Path.Combine(directory.FullName, "docker");
        await File.WriteAllTextAsync(docker, "#!/bin/sh\n[ \"$1\" = start ] || exit 0\nhead -c 2000000 /dev/zero >&2\necho done\nexit 3\n", TestContext.Current.CancellationToken);
        File.SetUnixFileMode(docker, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string? path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"{directory.FullName}{Path.PathSeparator}{path}");
        try
        {
            var runtime = new DockerCliRuntime(Options.Create(new ExecutorHostOptions()));
            var lines = new List<string>();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            int exitCode = await runtime.RunAsync(new SandboxRun("n", "/w", "p"), (line, _) =>
            {
                lines.Add(line);
                return Task.CompletedTask;
            }, timeout.Token);

            Assert.Equal(3, exitCode);
            Assert.Equal(["done"], lines);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            directory.Delete(recursive: true);
        }
    }

    // A stand-in daemon: the container is the file beside the script. Creating it takes a while, as with the real one.
    private const string Daemon = """
        #!/bin/sh
        c="$(dirname "$0")/container"
        case "$1" in
          create) sleep 1; : > "$c" ;;
          run) sleep 1; : > "$c"; echo line; exec sleep 5 ;;
          start) [ -e "$c" ] || exit 1; echo line; exec sleep 5 ;;
          rm) rm -f "$c" ;;
        esac

        """;

    [Fact]
    public async Task Run_CancelledWhileTheContainerIsCreated_LeavesNoContainer()
    {
        if (OperatingSystem.IsWindows())
            return;
        await WithDockerAsync(Daemon, async (runtime, directory) =>
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.RunAsync(new SandboxRun("n", "/w", "p"), (_, _) => Task.CompletedTask, cancel.Token));

            // Long enough for a creation that was still under way.
            await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
            Assert.False(File.Exists(Path.Combine(directory, "container")));
        });
    }

    [Fact]
    public async Task Run_HandlingALineFails_RemovesTheContainer()
    {
        if (OperatingSystem.IsWindows())
            return;
        await WithDockerAsync(Daemon, async (runtime, directory) =>
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => runtime.RunAsync(new SandboxRun("n", "/w", "p"), (_, _) => throw new InvalidDataException(), TestContext.Current.CancellationToken));

            Assert.False(File.Exists(Path.Combine(directory, "container")));
        });
    }

    // Runs with <paramref name="script"/> as the docker on the PATH.
    private static async Task WithDockerAsync(string script, Func<DockerCliRuntime, string, Task> test)
    {
        if (OperatingSystem.IsWindows())
            return;
        DirectoryInfo directory = Directory.CreateTempSubdirectory("fake-docker-");
        string docker = Path.Combine(directory.FullName, "docker");
        await File.WriteAllTextAsync(docker, script.ReplaceLineEndings("\n"), TestContext.Current.CancellationToken);
        File.SetUnixFileMode(docker, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        string? path = Environment.GetEnvironmentVariable("PATH");
        Environment.SetEnvironmentVariable("PATH", $"{directory.FullName}{Path.PathSeparator}{path}");
        try
        {
            await test(new DockerCliRuntime(Options.Create(new ExecutorHostOptions())), directory.FullName);
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", path);
            directory.Delete(recursive: true);
        }
    }
}
