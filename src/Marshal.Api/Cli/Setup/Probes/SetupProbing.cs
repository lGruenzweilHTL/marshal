using Marshal.Abstractions.Setup;
using System.Security.Cryptography;
using System.Text;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Runs a probe for a step: once per answer, then a warning (with "continue", "try again" and "go back") when it found a problem.
/// A result is kept under the key of the answer, so going back and forward again does not test or ask again, and a changed answer
/// has a new key. A probe that fails for a reason of its own is a warning too: a test never blocks the setup.
/// </summary>
internal static class SetupProbing
{
    public static SetupPart Run(ISetupPrompter prompter, SetupDraft draft, string warningId, string key, ISetupProbe probe, Action<ProbeResult> store)
    {
        if (draft.Probed.TryGetValue(key, out ProbeResult? known))
        {
            // Already tested and decided: pass this point in whichever direction the operator is going.
            store(known);
            return SetupPart.Skip;
        }

        while (true)
        {
            ProbeResult result = Test(probe, draft);
            if (result.Status != ProbeStatus.Warning)
            {
                draft.Probed[key] = result;
                store(result);
                return SetupPart.Next;
            }

            switch (prompter.Warn(warningId, result.Message, canRetry: true))
            {
                case SetupWarningChoice.Continue:
                    draft.Probed[key] = result;
                    store(result);
                    return SetupPart.Next;
                case SetupWarningChoice.Back:
                    return SetupPart.Back;
            }
        }
    }

    /// <summary>A key that changes with the answer. Secrets only enter as a hash.</summary>
    public static string Key(string kind, params string[] parts) =>
        kind + "|" + string.Join("|", parts.Select(part => part.Length > 24 ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(part)))[..16] : part));

    private static ProbeResult Test(ISetupProbe probe, SetupDraft draft)
    {
        try
        {
            return probe.ProbeAsync(draft, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            return new ProbeResult(ProbeStatus.Warning, $"The test could not be run ({failure.GetType().Name}). You can continue.");
        }
    }
}
