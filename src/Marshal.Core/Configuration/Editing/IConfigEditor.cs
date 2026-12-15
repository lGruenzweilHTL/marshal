using Marshal.Abstractions;
using Marshal.Abstractions.Audit;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// The save pipeline of the config editor: every edit style (raw text, patch, create, delete, restore) goes through the same
/// checks. Order: demo mode, read-only directory, path and kind, version, build the text, validate (nothing is written on
/// errors), history copy, atomic write, reload, audit.
/// </summary>
public interface IConfigEditor
{
    /// <summary>Replaces a file with <paramref name="text"/> when it still has <paramref name="expectedVersion"/>.</summary>
    Task<ConfigEditOutcome> SaveAsync(ConfigActor actor, string path, string text, string expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Applies patch operations to the file's YAML (the frontmatter for Markdown files) and saves the result.</summary>
    Task<ConfigEditOutcome> PatchAsync(ConfigActor actor, string path, IReadOnlyList<YamlPatchOperation> operations, string expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>Creates a file that does not exist yet (the version is <see cref="ConfigFileVersion.Absent"/>); the kind's naming rules apply.</summary>
    Task<ConfigEditOutcome> CreateAsync(ConfigActor actor, string path, string text, CancellationToken cancellationToken = default);

    /// <summary>Deletes a file (a skill's <c>SKILL.md</c> deletes the skill folder) when it still has <paramref name="expectedVersion"/>; a history copy is kept.</summary>
    Task<ConfigEditOutcome> DeleteAsync(ConfigActor actor, string path, string expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the content of a history copy over the file like <see cref="SaveAsync"/> (same checks, audited as a restore).
    /// <paramref name="expectedVersion"/> is the file's current version, <see cref="ConfigFileVersion.Absent"/> for a deleted file.
    /// For a skill file the copy of the skill folder is used and only the file at <paramref name="path"/> is restored.
    /// </summary>
    Task<ConfigEditOutcome> RestoreAsync(ConfigActor actor, string path, string historyId, string expectedVersion, CancellationToken cancellationToken = default);

    /// <summary>
    /// Dry run of raw text: every error the save would report, nothing is written. Works in demo mode and on a read-only directory.
    /// For a file that does not exist the kind's naming rules are checked too. A failed result means the path is unusable.
    /// </summary>
    Task<Result<IReadOnlyList<ConfigValidationError>>> ValidateAsync(string path, string text, CancellationToken cancellationToken = default);

    /// <summary>Dry run of patch operations on the file as it is now. A failed result carries the patcher's error (<c>config.raw_only</c>, ...).</summary>
    Task<Result<IReadOnlyList<ConfigValidationError>>> ValidatePatchAsync(string path, IReadOnlyList<YamlPatchOperation> operations, CancellationToken cancellationToken = default);

    /// <summary>The history copies of a file, newest first. A skill file lists the copies of its folder.</summary>
    Task<Result<IReadOnlyList<ConfigHistoryEntry>>> ListHistoryAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>The content of one history copy.</summary>
    Task<Result<ConfigHistorySnapshot>> ReadHistoryAsync(string path, string historyId, CancellationToken cancellationToken = default);
}

/// <summary>Who edits, for the audit entry.</summary>
/// <param name="Kind">User or API token.</param>
/// <param name="Id">User id or token id.</param>
public sealed record ConfigActor(AuditActorKind Kind, string? Id);

/// <summary>
/// The outcome of a write. On success <see cref="Version"/> is the new version (<c>null</c> after a delete). A failure has
/// an <see cref="Error"/>; <c>config.invalid</c> lists every problem in <see cref="Errors"/>.
/// </summary>
/// <param name="Error">The failure, or <c>null</c> on success.</param>
/// <param name="Errors">Validation problems for <c>config.invalid</c>, else empty.</param>
/// <param name="Version">The file's new version on success.</param>
/// <param name="ReloadError">Why the reload after the write failed (the file is written anyway), or <c>null</c>.</param>
/// <param name="RestartRequired">True when the change only applies after a restart.</param>
public sealed record ConfigEditOutcome(Error? Error, IReadOnlyList<ConfigValidationError> Errors, string? Version, string? ReloadError, bool RestartRequired)
{
    /// <summary>True when the change was written.</summary>
    public bool IsSuccess => Error is null;

    /// <summary>A failed outcome.</summary>
    public static ConfigEditOutcome Failed(Error error) => new(error, [], null, null, false);

    /// <summary>A failed outcome with validation problems.</summary>
    public static ConfigEditOutcome Invalid(IReadOnlyList<ConfigValidationError> errors) =>
        new(new Error(ConfigEditorErrors.Invalid, $"The content has {errors.Count} problem(s).", ErrorType.Validation), errors, null, null, false);
}

/// <summary>Whether the instance is a demo instance, where config editing is off.</summary>
public interface IConfigDemoMode
{
    /// <summary>True when demo mode is on.</summary>
    bool IsDemo { get; }
}

/// <summary>Error codes of <see cref="IConfigEditor"/> (besides those of <see cref="ConfigFileErrors"/> and <see cref="YamlPatchErrorCodes"/>).</summary>
public static class ConfigEditorErrors
{
    /// <summary>Demo mode is on.</summary>
    public const string Demo = "config.demo";

    /// <summary>No file kind matches the path.</summary>
    public const string NotEditable = "config.not_editable";

    /// <summary>The content failed validation; the list is in <see cref="ConfigEditOutcome.Errors"/>.</summary>
    public const string Invalid = "config.invalid";
}
