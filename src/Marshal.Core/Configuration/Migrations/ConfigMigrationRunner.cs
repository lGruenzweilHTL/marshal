using System.Globalization;
using System.Text;
using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Configuration.Migrations;

/// <summary>
/// Applies the migrations between two releases to the config directory. Everything happens in memory first: the migrations
/// run in order of <see cref="IConfigMigration.To"/>, the result is validated, and only then are the changed files written
/// atomically through the config file store. A failure writes nothing. A second run finds nothing to change.
/// </summary>
public sealed class ConfigMigrationRunner(
    IConfigFileStore store,
    IYamlPatcher patcher,
    IConfigCandidateValidator validator,
    IReadOnlyList<IConfigMigration> migrations)
{
    public const string ValidationFailedCode = "config.migration_invalid";
    public const string MigrationFailedCode = "config.migration_failed";

    /// <summary>
    /// Runs the migrations with <c>from &lt; To &lt;= to</c>. <paramref name="from"/> is the version the config was written
    /// for, <paramref name="to"/> the release being installed.
    /// </summary>
    public async Task<Result<ConfigMigrationReport>> RunAsync(Version from, Version to, CancellationToken cancellationToken = default)
    {
        IConfigMigration[] due = [.. migrations.Where(migration => migration.To > from && migration.To <= to).OrderBy(migration => migration.To).ThenBy(migration => migration.Name, StringComparer.Ordinal)];
        if (due.Length == 0)
            return new ConfigMigrationReport([], []);

        var originals = new Dictionary<string, string>(StringComparer.Ordinal);
        var versions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (ConfigFileEntry entry in await store.ListAsync(cancellationToken))
        {
            Result<ConfigFileContent> content = await store.ReadAsync(entry.Path, cancellationToken);
            if (content.IsFailure)
                return content.Error;
            if (content.Value.Text is { } text)
            {
                originals[entry.Path] = text;
                versions[entry.Path] = content.Value.Version;
            }
        }

        var folder = new ConfigFolder(originals);
        var changes = new List<string>();
        foreach (IConfigMigration migration in due)
        {
            Result<IReadOnlyList<string>> applied = migration.Apply(folder, patcher);
            if (applied.IsFailure)
                return new Error(MigrationFailedCode, $"Config migration '{migration.Name}' failed: {applied.Error.Message}", ErrorType.Failure);
            changes.AddRange(applied.Value);
        }

        IReadOnlyDictionary<string, string> changed = folder.Changed;
        if (changed.Count == 0)
            return new ConfigMigrationReport(changes, []);

        IReadOnlyList<ConfigValidationError> problems = validator.Validate(folder.Files);
        if (problems.Count > 0)
        {
            var message = new StringBuilder("The migrated configuration is not valid; nothing was changed:");
            foreach (ConfigValidationError problem in problems)
                message.Append(CultureInfo.InvariantCulture, $"\n  {problem}");
            return new Error(ValidationFailedCode, message.ToString(), ErrorType.Validation);
        }

        var written = new List<string>();
        foreach ((string path, string text) in changed.OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            Result<string> result = await store.WriteAsync(path, text, versions.GetValueOrDefault(path, ConfigFileVersion.Absent), cancellationToken: cancellationToken);
            if (result.IsFailure)
            {
                await RestoreAsync(written, originals, cancellationToken);
                return result.Error;
            }

            written.Add(path);
        }

        return new ConfigMigrationReport(changes, written);
    }

    private async Task RestoreAsync(List<string> written, Dictionary<string, string> originals, CancellationToken cancellationToken)
    {
        foreach (string path in written)
        {
            Result<ConfigFileContent> current = await store.ReadAsync(path, cancellationToken);
            if (current.IsFailure)
                continue;
            if (originals.TryGetValue(path, out string? original))
                await store.WriteAsync(path, original, current.Value.Version, cancellationToken: cancellationToken);
            else
                await store.DeleteAsync(path, current.Value.Version, cancellationToken: cancellationToken);
        }
    }
}
