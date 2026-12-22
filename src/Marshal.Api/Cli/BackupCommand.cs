using Marshal.Abstractions;
using Marshal.Abstractions.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Marshal.Api.Cli;

/// <summary>
/// <c>marshal backup [--label &lt;name&gt;]</c>: the nightly backup on demand, into <c>&lt;stamp&gt;-manual</c> or
/// <c>&lt;stamp&gt;-&lt;name&gt;</c>, which the nightly rotation never deletes. Prints the folder. Safe while Marshal runs.
/// </summary>
internal sealed class BackupCommand(IManualBackup backup, TextWriter output, TextWriter error)
{
    private const string Usage = """
        Usage:
          marshal backup [--label <name>]    writes a backup to /data/backups/<stamp>-<name> (default name: manual) and prints the folder
        """;

    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        string? label;
        switch (args)
        {
            case []:
                label = null;
                break;
            case ["--label", { } value]:
                label = value;
                break;
            default:
                await error.WriteLineAsync(Usage);
                return 2;
        }

        try
        {
            Result<BackupOutcome> result = await backup.BackupAsync(label, ct);
            if (result.IsFailure)
            {
                await error.WriteLineAsync(result.Error.Message);
                return 1;
            }

            await output.WriteLineAsync(result.Value.Folder);
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SqliteException or DbUpdateException or InvalidOperationException)
        {
            await error.WriteLineAsync($"Backup failed: {exception.Message}");
            return 1;
        }
    }
}
