using Marshal.Abstractions;
using Microsoft.Extensions.Logging;

namespace Marshal.Plugins.Scripting;

/// <summary>
/// Runs every call in an own Jint engine on an own thread. The thread has a large stack, because a stack overflow would
/// end Marshal, and the caller never depends on the thread ending.
/// </summary>
public sealed partial class JintScriptHost(PluginLimits limits, TimeProvider time, ILogger<JintScriptHost> logger) : IPluginScriptHost, IDisposable
{
    // Ending a nested script takes up to ten times the stack the script used, so this is far above PluginLimits.StackBytes.
    // The system only provides the part that is used.
    private const int StackBytes = 128 * 1024 * 1024;

    private readonly SemaphoreSlim _running = new(limits.ParallelCalls, limits.ParallelCalls);

    /// <summary>Starts the thread of a call; replaced in tests, because the system may have no memory for one.</summary>
    internal Action<Thread> StartThread { get; set; } = thread => thread.Start();

    /// <inheritdoc />
    public PluginScriptParse Parse(string source, IReadOnlyCollection<string> tools) =>
        PluginScriptChecker.Parse(source, tools, limits.RegexTime);

    /// <inheritdoc />
    public async Task<Result<string>> RunAsync(PluginScript script, PluginScriptCall call, CancellationToken cancellationToken)
    {
        if (!await _running.WaitAsync(limits.TotalTime, cancellationToken))
        {
            return PluginErrors.Busy;
        }

        var done = new TaskCompletionSource<Result<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() => RunThread(script, call, done, cancellationToken), StackBytes)
        {
            IsBackground = true,
            Name = $"plugin {call.PluginId}",
        };
        try
        {
            StartThread(thread);
        }
        catch (Exception exception) when (exception is OutOfMemoryException or ThreadStartException)
        {
            Release();
            LogUnexpected(logger, exception, call.PluginId, call.Tool.Name);
            return PluginErrors.Failed(call.PluginId, call.Tool.Name);
        }

        try
        {
            Result<string> result = await done.Task.WaitAsync(limits.TotalTime + limits.StopGrace, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (TimeoutException)
        {
            LogStuck(logger, call.PluginId, call.Tool.Name);
            return PluginErrors.Time;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _running.Dispose();

    private void RunThread(PluginScript script, PluginScriptCall call, TaskCompletionSource<Result<string>> done, CancellationToken cancellationToken)
    {
        Result<string> result = PluginErrors.Failed(call.PluginId, call.Tool.Name);
        try
        {
            using var turn = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            turn.CancelAfter(limits.TotalTime);
            result = new ScriptCall(script, call, limits, time, logger, turn.Token).Run();
        }
#pragma warning disable CA1031 // An exception on this thread would end Marshal.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogUnexpected(logger, exception, call.PluginId, call.Tool.Name);
        }
        finally
        {
            Release();
            done.SetResult(result);
        }
    }

    private void Release()
    {
        try
        {
            _running.Release();
        }
        catch (ObjectDisposedException)
        {
            // Marshal is shutting down while a script still ran.
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Plugin {Plugin}, tool {Tool}: the script did not stop after its time was over and still runs")]
    private static partial void LogStuck(ILogger logger, string plugin, string tool);

    [LoggerMessage(Level = LogLevel.Error, Message = "Plugin {Plugin}, tool {Tool}: unexpected failure of the script host")]
    private static partial void LogUnexpected(ILogger logger, Exception exception, string plugin, string tool);
}
