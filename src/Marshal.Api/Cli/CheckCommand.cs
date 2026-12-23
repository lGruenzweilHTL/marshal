using Marshal.Api.Cli.Checks;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Cli;

/// <summary>
/// <c>marshal check</c>: runs every check of the configured services one after the other and prints one line each
/// (<c>[ok]</c>, <c>[skip]</c> or <c>[FAIL]</c> with the fix). Exit code 0 when nothing failed, 2 otherwise. A failing
/// service never stops the others; exceptions are reduced to their type so no provider text or secret is printed.
/// </summary>
internal sealed class CheckCommand(IEnumerable<IInstanceCheckSource> sources, TextWriter output, TimeSpan timeout)
{
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        bool failed = false;
        foreach (IInstanceCheckSource source in sources)
        {
            (List<IInstanceCheck> checks, InstanceCheckResult? problem) = Enumerate(source);
            foreach (IInstanceCheck check in checks)
                failed |= await RunOneAsync(check, cancellationToken);
            if (problem is not null)
                failed |= await Print("config", problem);
        }

        return failed ? 2 : 0;
    }

    private static (List<IInstanceCheck> Checks, InstanceCheckResult? Problem) Enumerate(IInstanceCheckSource source)
    {
        InstanceCheckResult? problem = null;
        try
        {
            return ([.. source.GetChecks()], null);
        }
        catch (OptionsValidationException exception)
        {
            problem = InstanceCheckResult.Failed($"The configuration is invalid: {string.Join(" ", exception.Failures)}", "Correct marshal.yaml (the web config editor or the file) and run the check again.");
        }
        catch (Exception exception) when (exception is InvalidOperationException or FormatException or ArgumentException)
        {
            problem = InstanceCheckResult.Failed($"The configuration could not be read ({exception.GetType().Name}).", "Correct marshal.yaml and run the check again; the startup log names the key.");
        }

        return ([], problem);
    }

    private async Task<bool> RunOneAsync(IInstanceCheck check, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        InstanceCheckResult result;
        try
        {
            result = await check.RunAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            result = InstanceCheckResult.Failed($"No answer within {timeout.TotalSeconds:0} seconds.", "Check that the service is running and reachable from the Marshal container; a model that is still loading needs another try.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            result = InstanceCheckResult.Failed($"The call failed ({exception.GetType().Name}).", "Check the address, credentials and that the service is running; the Marshal log has details.");
        }

        return await Print(check.Id, result);
    }

    private async Task<bool> Print(string id, InstanceCheckResult result)
    {
        string tag = result.Status switch
        {
            InstanceCheckStatus.Ok => "[ok]  ",
            InstanceCheckStatus.Skipped => "[skip]",
            _ => "[FAIL]",
        };
        string fix = result.Fix is null ? "" : $" Fix: {result.Fix}";
        await output.WriteLineAsync($"{tag} {id}: {result.Message}{fix}");
        return result.Status == InstanceCheckStatus.Failed;
    }
}
