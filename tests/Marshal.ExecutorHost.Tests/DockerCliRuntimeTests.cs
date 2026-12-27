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

        IReadOnlyList<string> arguments = DockerCliRuntime.Arguments(run, options);

        Assert.Equal(["run", "--rm", "--name", "marshal-exec-1", "--network", "sandbox", "--env-file", "/run/secrets/sandbox.env",
            "--cap-drop", "ALL", "--security-opt", "no-new-privileges", "--memory", "2048m", "--pids-limit", "256",
            "-v", "/worktrees/1:/worktrees/1", "-w", "/worktrees/1", "marshal-claude",
            "claude", "--bare", "-p", "Fix the \"bug\"; rm -rf /", "--output-format", "stream-json", "--verbose",
            "--permission-mode", "bypassPermissions", "--max-turns", "40", "--max-budget-usd", "3"], arguments);
        Assert.DoesNotContain(arguments, argument => argument.Contains("docker.sock", StringComparison.Ordinal));
    }

    [Fact]
    public void Arguments_Defaults_LimitMemoryAndProcesses()
    {
        IReadOnlyList<string> arguments = DockerCliRuntime.Arguments(new SandboxRun("n", "/w", "p"), new ExecutorHostOptions());

        Assert.Contains("4096m", arguments);
        Assert.Equal("512", arguments[arguments.ToList().IndexOf("--pids-limit") + 1]);
    }

    [Fact]
    public async Task Run_MuchErrorOutput_DoesNotBlock()
    {
        if (OperatingSystem.IsWindows())
            return;
        // A stand-in docker that writes more to stderr than a pipe holds before its output.
        DirectoryInfo directory = Directory.CreateTempSubdirectory("fake-docker-");
        string docker = Path.Combine(directory.FullName, "docker");
        await File.WriteAllTextAsync(docker, "#!/bin/sh\n[ \"$1\" = run ] || exit 0\nhead -c 2000000 /dev/zero >&2\necho done\nexit 3\n", TestContext.Current.CancellationToken);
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
}
