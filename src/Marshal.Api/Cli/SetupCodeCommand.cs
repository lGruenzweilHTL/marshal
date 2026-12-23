using Marshal.Abstractions.Identity;

namespace Marshal.Api.Cli;

/// <summary>
/// <c>marshal setup-code</c>: creates the one-time code that claims the admin account and prints it once. A new call
/// replaces the old code. While the account exists it prints no code.
/// </summary>
internal sealed class SetupCodeCommand(ISetupCodes codes, TextWriter output, TextWriter error)
{
    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        if (args.Count > 0)
        {
            await error.WriteLineAsync("Usage: marshal setup-code");
            return 1;
        }

        if (await codes.IssueAsync(cancellationToken) is not { } code)
        {
            await output.WriteLineAsync("The admin account already exists, so no setup code is needed.");
            return 0;
        }

        await output.WriteLineAsync("Setup code for the admin account (it works once; a new call replaces it):");
        await output.WriteLineAsync(code);
        await output.WriteLineAsync("Open /setup in the browser and enter it there.");
        return 0;
    }
}
