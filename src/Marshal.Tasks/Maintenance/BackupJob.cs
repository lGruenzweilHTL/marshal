using System.Globalization;
using System.Text.RegularExpressions;
using Marshal.Abstractions;
using Marshal.Abstractions.Tasks;
using Marshal.Core.Configuration;
using Marshal.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marshal.Tasks.Maintenance;

/// <summary>
/// Nightly backup (system job <c>backup</c>): a folder <c>/data/backups/&lt;yyyyMMdd-HHmmss&gt;</c> (UTC) with an
/// online copy of the database (<c>VACUUM INTO</c>), a copy of the Data Protection keys and of the local HTTPS certificate folder (without the keys the stored
/// secrets cannot be decrypted after a restore) and the memory export of every owner. Only the newest
/// <see cref="MaintenanceOptions.BackupCopies"/> dated folders are kept; other folders are never touched.
/// <see cref="BackupAsync"/> (<c>marshal backup</c>) writes the same contents into <c>&lt;stamp&gt;-manual</c> or
/// <c>&lt;stamp&gt;-&lt;label&gt;</c>; that name does not match the dated pattern, so pruning never deletes it.
/// </summary>
public sealed partial class BackupJob(
    IDbContextFactory<MarshalDbContext> contexts,
    MemoryExportJob exports,
    IOptions<PathsOptions> paths,
    IOptions<MaintenanceOptions> options,
    TimeProvider time,
    ILogger<BackupJob> logger) : ISystemJob, IManualBackup
{
    public const string JobName = "backup";

    private const string StampFormat = "yyyyMMdd-HHmmss";

    public string Name => JobName;

    public async Task<Result<string>> RunAsync(CancellationToken cancellationToken)
    {
        BackupOutcome outcome = await WriteAsync(suffix: null, cancellationToken);
        int deleted = Prune(Path.GetDirectoryName(outcome.Folder)!);
        LogBackedUp(outcome.Folder, deleted);
        return outcome.Summary + string.Create(CultureInfo.InvariantCulture, $"; {deleted} older backups deleted.");
    }

    /// <summary>
    /// A manual backup into <c>&lt;stamp&gt;-&lt;label&gt;</c> (<c>manual</c> without a label). Never prunes, and is never
    /// pruned. Fails for an invalid label or when the folder already exists.
    /// </summary>
    public async Task<Result<BackupOutcome>> BackupAsync(string? label, CancellationToken cancellationToken)
    {
        if (label is not null && !Label().IsMatch(label))
            return Result.Failure<BackupOutcome>(new Error("backup.label_invalid", "The label may only hold letters, digits, '.', '_' and '-', and must start with a letter or digit."));

        string suffix = label ?? "manual";
        string folder = Path.Combine(paths.Value.Data, "backups", $"{Stamp(time)}-{suffix}");
        if (Directory.Exists(folder))
            return Result.Failure<BackupOutcome>(new Error("backup.exists", $"The backup folder {folder} already exists; wait a second and run it again."));

        BackupOutcome outcome = await WriteAsync(suffix, cancellationToken);
        LogBackedUp(outcome.Folder, 0);
        return outcome;
    }

    private async Task<BackupOutcome> WriteAsync(string? suffix, CancellationToken cancellationToken)
    {
        string backups = Path.Combine(paths.Value.Data, "backups");
        string stamp = Stamp(time);
        string folder = Path.Combine(backups, suffix is null ? stamp : $"{stamp}-{suffix}");
        Directory.CreateDirectory(folder);

        string database = Path.Combine(folder, "marshal.db");
        await using (MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken))
            await db.Database.ExecuteSqlAsync($"VACUUM INTO {database}", cancellationToken);

        string keys = Path.Combine(paths.Value.Data, "keys");
        bool keysCopied = Directory.Exists(keys);
        if (keysCopied)
            CopyDirectory(keys, Path.Combine(folder, "keys"));
        else
            LogNoKeys(keys);

        // The local HTTPS root and certificate: like the keys, restoring them keeps devices that trust the root working.
        string tls = Path.Combine(paths.Value.Data, "tls");
        if (Directory.Exists(tls))
        {
            string tlsCopy = Path.Combine(folder, "tls");
            CopyDirectory(tls, tlsCopy);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(tlsCopy, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        int exported = await exports.ExportAllAsync(folder, cancellationToken);
        return new BackupOutcome(folder, string.Create(CultureInfo.InvariantCulture,
            $"Backup {Path.GetFileName(folder)}: database, {(keysCopied ? "keys" : "no keys (none yet)")} and {exported} memory exports"));
    }

    private static string Stamp(TimeProvider time) => time.GetUtcNow().UtcDateTime.ToString(StampFormat, CultureInfo.InvariantCulture);

    private int Prune(string backups)
    {
        string[] old = [.. Directory.GetDirectories(backups)
            .Where(directory => DatedFolder().IsMatch(Path.GetFileName(directory)))
            .OrderByDescending(directory => Path.GetFileName(directory), StringComparer.Ordinal)
            .Skip(Math.Max(1, options.Value.BackupCopies))];
        foreach (string directory in old)
            Directory.Delete(directory, recursive: true);
        return old.Length;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        foreach (string directory in Directory.GetDirectories(source))
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
    }

    [GeneratedRegex(@"^\d{8}-\d{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex DatedFolder();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Label();

    [LoggerMessage(Level = LogLevel.Information, Message = "Backed up to {Folder}; {Deleted} older backups deleted")]
    private partial void LogBackedUp(string folder, int deleted);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No Data Protection keys at {Keys} to back up")]
    private partial void LogNoKeys(string keys);
}
