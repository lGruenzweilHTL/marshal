using System.Text.RegularExpressions;
using Marshal.Abstractions;
using Marshal.Abstractions.Audit;
using Microsoft.Extensions.Logging;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// <see cref="IConfigEditor"/> over the file store, the history, the file kinds and the YAML patcher. Concurrency is the
/// store's: it re-checks the version under the file's lock, so a save that lost a race leaves neither a write nor a history copy.
/// </summary>
public sealed partial class ConfigEditor(
    IConfigFileStore store,
    IConfigHistory history,
    IEnumerable<IConfigFileKind> kinds,
    IYamlPatcher patcher,
    IAuditLog audit,
    IConfigDemoMode demo,
    IConfigSecretScanner scanner,
    ILogger<ConfigEditor>? logger = null) : IConfigEditor
{
    private const int MaxAuditDiffLines = 200;
    private const string SkillFile = "SKILL.md";
    private readonly IConfigFileKind[] _kinds = [.. kinds];

    /// <inheritdoc />
    public Task<ConfigEditOutcome> SaveAsync(ConfigActor actor, string path, string text, string expectedVersion, CancellationToken cancellationToken = default) =>
        WriteAsync(actor, path, expectedVersion, "config.save", null, (_, _) => Task.FromResult<Result<string>>(text), cancellationToken);

    /// <inheritdoc />
    public Task<ConfigEditOutcome> CreateAsync(ConfigActor actor, string path, string text, CancellationToken cancellationToken = default) =>
        WriteAsync(actor, path, ConfigFileVersion.Absent, "config.create", null, (_, _) => Task.FromResult<Result<string>>(text), cancellationToken);

    /// <inheritdoc />
    public Task<ConfigEditOutcome> PatchAsync(ConfigActor actor, string path, IReadOnlyList<YamlPatchOperation> operations, string expectedVersion, CancellationToken cancellationToken = default) =>
        WriteAsync(actor, path, expectedVersion, "config.save", null, (kind, current) => Task.FromResult(Patch(kind, path, current, operations)), cancellationToken);

    /// <inheritdoc />
    public Task<ConfigEditOutcome> RestoreAsync(ConfigActor actor, string path, string historyId, string expectedVersion, CancellationToken cancellationToken = default) =>
        WriteAsync(
            actor,
            path,
            expectedVersion,
            "config.restore",
            historyId,
            async (kind, _) =>
            {
                Result<ConfigHistorySnapshot> snapshot = await history.ReadAsync(HistoryKey(kind, path), historyId, cancellationToken);
                if (snapshot.IsFailure)
                    return snapshot.Error;
                return snapshot.Value.Files.TryGetValue(FileInCopy(kind, path), out string? text) ? text : ConfigFileErrors.Missing(path);
            },
            cancellationToken);

    /// <inheritdoc />
    public async Task<ConfigEditOutcome> DeleteAsync(ConfigActor actor, string path, string expectedVersion, CancellationToken cancellationToken = default)
    {
        if (Gate() is { } refused)
            return ConfigEditOutcome.Failed(refused);
        Result<(IConfigFileKind Kind, ConfigFileContent Content)> prepared = await PrepareAsync(path, cancellationToken);
        if (prepared.IsFailure)
            return ConfigEditOutcome.Failed(prepared.Error);

        (IConfigFileKind kind, ConfigFileContent current) = prepared.Value;
        if (!current.Exists)
            return ConfigEditOutcome.Failed(ConfigFileErrors.Missing(path));
        if (current.Version != expectedVersion)
            return ConfigEditOutcome.Failed(ConfigFileErrors.Stale(path));

        bool folder = kind.Name == "skill" && FileInCopy(kind, path) == SkillFile;
        Result deleted = await store.DeleteAsync(
            path,
            expectedVersion,
            (_, token) => KeepCopyAsync(HistoryKey(kind, path), token),
            folder,
            cancellationToken);
        if (deleted.IsFailure)
            return ConfigEditOutcome.Failed(deleted.Error);

        string? reloadError = Reload(kind, path);
        string? auditWarning = await RecordAsync(actor, "config.delete", path, kind, null, current.Text, null, null, cancellationToken);
        return new ConfigEditOutcome(null, [], null, Warnings(reloadError, auditWarning), kind.RequiresRestart);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<ConfigValidationError>>> ValidateAsync(string path, string text, CancellationToken cancellationToken = default)
    {
        Result<(IConfigFileKind Kind, ConfigFileContent Content)> prepared = await PrepareAsync(path, cancellationToken);
        if (prepared.IsFailure)
            return prepared.Error;
        return Result.Success<IReadOnlyList<ConfigValidationError>>(Check(prepared.Value.Kind, path, text, prepared.Value.Content.Exists));
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<ConfigValidationError>>> ValidatePatchAsync(string path, IReadOnlyList<YamlPatchOperation> operations, CancellationToken cancellationToken = default)
    {
        Result<(IConfigFileKind Kind, ConfigFileContent Content)> prepared = await PrepareAsync(path, cancellationToken);
        if (prepared.IsFailure)
            return prepared.Error;

        Result<string> text = Patch(prepared.Value.Kind, path, prepared.Value.Content, operations);
        if (text.IsFailure)
            return text.Error;
        return Result.Success<IReadOnlyList<ConfigValidationError>>(Check(prepared.Value.Kind, path, text.Value, true));
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<ConfigHistoryEntry>>> ListHistoryAsync(string path, CancellationToken cancellationToken = default)
    {
        Result<IConfigFileKind> kind = KindOf(path);
        return kind.IsFailure ? kind.Error : await history.ListAsync(HistoryKey(kind.Value, path), cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<ConfigHistorySnapshot>> ReadHistoryAsync(string path, string historyId, CancellationToken cancellationToken = default)
    {
        Result<IConfigFileKind> kind = KindOf(path);
        return kind.IsFailure ? kind.Error : await history.ReadAsync(HistoryKey(kind.Value, path), historyId, cancellationToken);
    }

    private async Task<ConfigEditOutcome> WriteAsync(
        ConfigActor actor,
        string path,
        string expectedVersion,
        string action,
        string? historyId,
        Func<IConfigFileKind, ConfigFileContent, Task<Result<string>>> buildText,
        CancellationToken cancellationToken)
    {
        if (Gate() is { } refused)
            return ConfigEditOutcome.Failed(refused);
        Result<(IConfigFileKind Kind, ConfigFileContent Content)> prepared = await PrepareAsync(path, cancellationToken);
        if (prepared.IsFailure)
            return ConfigEditOutcome.Failed(prepared.Error);

        (IConfigFileKind kind, ConfigFileContent current) = prepared.Value;
        if (current.Version != expectedVersion)
            return ConfigEditOutcome.Failed(ConfigFileErrors.Stale(path));

        Result<string> built = await buildText(kind, current);
        if (built.IsFailure)
            return ConfigEditOutcome.Failed(built.Error);

        List<ConfigValidationError> errors = Check(kind, path, built.Value, current.Exists);
        if (errors.Count > 0)
            return ConfigEditOutcome.Invalid(errors);

        Result<string> written = await store.WriteAsync(
            path,
            built.Value,
            expectedVersion,
            (_, token) => KeepCopyAsync(HistoryKey(kind, path), token),
            cancellationToken);
        if (written.IsFailure)
            return ConfigEditOutcome.Failed(written.Error);

        string? reloadError = Reload(kind, path);
        string recorded = action == "config.save" && !current.Exists ? "config.create" : action;
        string? auditWarning = await RecordAsync(actor, recorded, path, kind, written.Value, current.Text, built.Value, historyId, cancellationToken);
        return new ConfigEditOutcome(null, [], written.Value, Warnings(reloadError, auditWarning), kind.RequiresRestart);
    }

    // Demo mode first, then a read-only directory; the version check comes later.
    private Error? Gate()
    {
        if (demo.IsDemo)
            return new Error(ConfigEditorErrors.Demo, "Config editing is off in demo mode.", ErrorType.Conflict);
        return store.IsWritable() ? null : ConfigFileErrors.NotWritable();
    }

    private Result<IConfigFileKind> KindOf(string path)
    {
        Result<string> resolved = store.Resolve(path);
        if (resolved.IsFailure)
            return resolved.Error;
        if (_kinds.FirstOrDefault(kind => kind.Matches(path)) is not { } found)
            return new Error(ConfigEditorErrors.NotEditable, "This file cannot be edited.", ErrorType.NotFound);
        return Result.Success(found);
    }

    private async Task<Result<(IConfigFileKind, ConfigFileContent)>> PrepareAsync(string path, CancellationToken cancellationToken)
    {
        Result<IConfigFileKind> kind = KindOf(path);
        if (kind.IsFailure)
            return kind.Error;
        Result<ConfigFileContent> content = await store.ReadAsync(path, cancellationToken);
        if (content.IsFailure)
            return content.Error;
        return (kind.Value, content.Value);
    }

    private static List<ConfigValidationError> Check(IConfigFileKind kind, string path, string text, bool exists)
    {
        var errors = new List<ConfigValidationError>();
        if (!exists && kind.ValidateName(path) is { } name)
            errors.Add(name);
        errors.AddRange(kind.Validate(path, text));
        return errors;
    }

    private async Task<Result> KeepCopyAsync(string historyKey, CancellationToken cancellationToken)
    {
        Result<ConfigHistoryEntry?> copy = await history.CopyAsync(historyKey, cancellationToken);
        return copy.IsFailure ? Result.Failure(copy.Error) : Result.Success();
    }

    private static string? Reload(IConfigFileKind kind, string path)
    {
        Result reloaded = kind.Reload(path);
        return reloaded.IsFailure ? reloaded.Error.Message : null;
    }

    // A skill keeps one history for its folder (skills/<name>); every other file keeps its own.
    private static string HistoryKey(IConfigFileKind kind, string path) =>
        kind.Name == "skill" && path.Split('/') is [var directory, var skill, ..] ? $"{directory}/{skill}" : path;

    // The name of the file inside a history copy: the whole path in a folder copy's skill, else the file name.
    private static string FileInCopy(IConfigFileKind kind, string path) =>
        kind.Name == "skill" && path.Split('/', 3) is [_, _, var rest] ? rest : path[(path.LastIndexOf('/') + 1)..];

    private Result<string> Patch(IConfigFileKind kind, string path, ConfigFileContent current, IReadOnlyList<YamlPatchOperation> operations)
    {
        if (current.Text is not { } text)
            return ConfigFileErrors.Missing(path);

        if (path.EndsWith(".yaml", StringComparison.Ordinal) || path.EndsWith(".yml", StringComparison.Ordinal))
            return patcher.Apply(text, operations);

        string reason = "This file has no YAML the form can edit";
        if (kind.Name is "skill" or "template" && path.EndsWith(".md", StringComparison.Ordinal))
        {
            if (text.Contains('\r', StringComparison.Ordinal))
            {
                reason = "This file uses CRLF line endings, which the form cannot edit";
            }
            else
            {
                Match match = Frontmatter().Match(text);
                if (match.Success)
                {
                    Group yaml = match.Groups[1];
                    Result<string> patched = patcher.Apply(yaml.Value, operations);
                    return patched.IsFailure ? patched.Error : string.Concat(text.AsSpan(0, yaml.Index), patched.Value, text.AsSpan(yaml.Index + yaml.Length));
                }

                reason = "This file has no frontmatter (a YAML block between two --- lines) the form can edit";
            }
        }

        return new Error(YamlPatchErrorCodes.RawOnly, $"{reason}; use the raw editor.", ErrorType.Validation);
    }

    // The file is written either way; what went wrong afterwards travels with the success.
    private static string? Warnings(string? reloadError, string? auditWarning) =>
        reloadError is null ? auditWarning : auditWarning is null ? reloadError : $"{reloadError} {auditWarning}";

    // Returns a warning when the audit entry could not be written: the change is already on disk and must not look failed.
    private async Task<string?> RecordAsync(ConfigActor actor, string action, string path, IConfigFileKind kind, string? version, string? before, string? after, string? historyId, CancellationToken cancellationToken)
    {
        IReadOnlyList<LineDiffLine> diff = LineDiff.Compute(before, after);
        var details = new Dictionary<string, object?>
        {
            ["path"] = path,
            ["kind"] = kind.Name,
            ["version"] = version,
            ["added"] = diff.Count(line => line.Kind == LineDiffKind.Added),
            ["removed"] = diff.Count(line => line.Kind == LineDiffKind.Removed),
            ["diff"] = LineDiff.FormatChanges(diff, MaxAuditDiffLines),
        };
        // A literal secret written outside the editor is in the old text: the log names the change, never the line.
        if (before is not null && MayHoldSecret(path, before))
        {
            details.Remove("diff");
            details["diffWithheld"] = true;
        }

        if (historyId is not null)
            details["historyId"] = historyId;
        try
        {
            await audit.RecordAsync(new AuditEntry(actor.Kind, actor.Id, action, path, details), cancellationToken);
            return null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (logger is not null)
                LogAuditFailed(logger, exception, path);
            return "The change was saved, but the audit log entry could not be written.";
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Writing the audit entry for config file {Path} failed")]
    private static partial void LogAuditFailed(ILogger logger, Exception exception, string path);

    // YAML that does not parse cannot be checked by key, so it counts as holding one.
    private bool MayHoldSecret(string path, string text)
    {
        if (scanner.ScanText(path, text).Count > 0)
            return true;

        string yaml = text;
        if (path.EndsWith(".md", StringComparison.Ordinal))
        {
            if (MarkdownFrontmatter.Split(text) is not { } split)
                return false;
            yaml = split.Yaml;
        }
        else if (!path.EndsWith(".yaml", StringComparison.Ordinal) && !path.EndsWith(".yml", StringComparison.Ordinal))
        {
            return false;
        }

        Result<IReadOnlyList<ConfigSecretFinding>> scan = scanner.Scan(path, yaml);
        return scan.IsFailure || scan.Value.Count > 0;
    }

    [GeneratedRegex(@"\A---\n(.*?)\n?---[ \t]*(?:\n|\z)", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Frontmatter();
}
