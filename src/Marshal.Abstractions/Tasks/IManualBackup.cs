namespace Marshal.Abstractions.Tasks;

/// <summary>An on-demand backup with the contents of the nightly one, kept apart from the nightly rotation (<c>marshal backup</c>).</summary>
public interface IManualBackup
{
    /// <summary>Writes a backup named after <paramref name="label"/> (<c>manual</c> when null) and returns where it went.</summary>
    Task<Result<BackupOutcome>> BackupAsync(string? label, CancellationToken cancellationToken);
}
