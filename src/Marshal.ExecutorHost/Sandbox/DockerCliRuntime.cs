using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;

namespace Marshal.ExecutorHost.Sandbox;

/// <summary>
/// <see cref="ISandboxRuntime"/> through the <c>docker</c> CLI of this host (rootless Docker or Sysbox): a throwaway
/// container on the allowlist network with only the session's clone mounted, no capabilities, and memory and process
/// limits, running <c>claude --bare -p</c> with stream-json output as the host's user, who owns the clone. Arguments are
/// passed as a list, never through a shell.
/// </summary>
public sealed class DockerCliRuntime(IOptions<ExecutorHostOptions> options) : ISandboxRuntime
{
    // Created first and started afterwards: once "create" has returned the container exists, so removing it is certain,
    // and a start that is still under way then finds nothing to start. "docker run" would create it at any later time.
    public async Task<int> RunAsync(SandboxRun run, Func<string, CancellationToken, Task> onLine, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using (Process create = Start(Arguments(run, options.Value, HostUser())))
            {
                // Not cancellable: a creation given up half way could still produce the container after its removal.
                await Task.WhenAll(DrainAsync(create.StandardOutput), DrainAsync(create.StandardError));
                await create.WaitForExitAsync(CancellationToken.None);
                if (create.ExitCode != 0)
                    return create.ExitCode;
            }

            cancellationToken.ThrowIfCancellationRequested();
            using Process process = Start(["start", "--attach", run.Name]);
            // Read all along and dropped: docker blocks once the pipe is full.
            Task errors = DrainAsync(process.StandardError);
            try
            {
                while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
                    await onLine(line, cancellationToken);
                await process.WaitForExitAsync(cancellationToken);
                await errors;
                return process.ExitCode;
            }
            finally
            {
                if (!process.HasExited)
                    process.Kill();
            }
        }
        finally
        {
            // However the run ends: nothing may stay behind that holds the API key or can still change the clone.
            await RemoveAsync(run.Name);
        }
    }

    /// <summary>
    /// The <c>docker</c> arguments for <paramref name="run"/>. The sandbox runs as <paramref name="user"/> (the host's user
    /// and group), except for root, which Claude Code refuses to skip permissions for.
    /// </summary>
    public static IReadOnlyList<string> Arguments(SandboxRun run, ExecutorHostOptions options, (uint Uid, uint Gid)? user) =>
    [
        "create", "--rm", "--name", run.Name, "--network", options.Network, "--env-file", options.EnvFile,
        "--cap-drop", "ALL", "--security-opt", "no-new-privileges",
        "--memory", $"{options.MemoryLimitMb.ToString(CultureInfo.InvariantCulture)}m",
        "--pids-limit", options.PidsLimit.ToString(CultureInfo.InvariantCulture),
        // The image has no entry for that user, so no home of its own either.
        .. user is { Uid: not 0 } host
            ? (string[])["--user", string.Create(CultureInfo.InvariantCulture, $"{host.Uid}:{host.Gid}"), "-e", "HOME=/tmp"]
            : [],
        "-v", $"{run.WorkDirectory}:{run.WorkDirectory}", "-w", run.WorkDirectory, options.Image,
        "claude", "--bare", "-p", run.Prompt, "--output-format", "stream-json", "--verbose",
        "--permission-mode", "bypassPermissions",
        "--max-turns", options.MaxTurns.ToString(CultureInfo.InvariantCulture),
        "--max-budget-usd", options.MaxBudgetUsd.ToString(CultureInfo.InvariantCulture),
    ];

    private static (uint Uid, uint Gid)? HostUser() => OperatingSystem.IsWindows() ? null : (GetEffectiveUserId(), GetEffectiveGroupId());

    [DllImport("libc", EntryPoint = "geteuid")]
    private static extern uint GetEffectiveUserId();

    [DllImport("libc", EntryPoint = "getegid")]
    private static extern uint GetEffectiveGroupId();

    private static Process Start(IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new InvalidOperationException("docker could not be started.");
    }

    private static Task DrainAsync(StreamReader output) => output.BaseStream.CopyToAsync(Stream.Null, CancellationToken.None);

    private static async Task RemoveAsync(string name)
    {
        using Process process = Start(["rm", "-f", name]);
        await Task.WhenAll(DrainAsync(process.StandardOutput), DrainAsync(process.StandardError));
        await process.WaitForExitAsync(CancellationToken.None);
    }
}
