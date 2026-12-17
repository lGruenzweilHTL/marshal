using Marshal.Abstractions.Identity;

namespace Marshal.Abstractions.Plugins;

/// <summary>
/// Remembers which version of each plugin an admin approved. Instance configuration, so it has no owner.
/// </summary>
public interface IPluginApprovals
{
    /// <summary>
    /// Records that the files of <paramref name="pluginId"/> now have <paramref name="fingerprint"/> and returns the state
    /// of that version: a new or changed version waits, the approved version is approved again.
    /// </summary>
    Task<PluginApproval> SeeAsync(string pluginId, string fingerprint, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>
    /// Approves or rejects the version with <paramref name="fingerprint"/>. Rejecting the approved version withdraws its
    /// approval.
    /// </summary>
    /// <param name="pluginId">The plugin.</param>
    /// <param name="fingerprint">The version that was reviewed.</param>
    /// <param name="files">The reviewed files, kept to show the differences of the next version.</param>
    /// <param name="approve">False to reject.</param>
    /// <param name="actor">Who decides.</param>
    /// <param name="at">When.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>The new state, or <c>plugin.changed</c> when another version is current, or <c>plugin.not_found</c>.</returns>
    Task<Result<PluginApproval>> DecideAsync(
        string pluginId, string fingerprint, IReadOnlyDictionary<string, string> files, bool approve, OwnerId actor, DateTimeOffset at, CancellationToken cancellationToken);
}

/// <summary>State of the current version of a plugin.</summary>
public enum PluginApprovalState
{
    /// <summary>Waits for a decision.</summary>
    Pending,

    /// <summary>May run.</summary>
    Approved,

    /// <summary>Was rejected or withdrawn.</summary>
    Rejected,
}

/// <summary>The decision about a plugin.</summary>
/// <param name="PluginId">The plugin.</param>
/// <param name="Fingerprint">Version that is in the folder now.</param>
/// <param name="State">State of that version.</param>
/// <param name="ApprovedFingerprint">Last approved version; null when none is or the approval was withdrawn.</param>
/// <param name="ApprovedFiles">Files of the last approved version by path.</param>
/// <param name="FirstSeen">When the current version was first seen.</param>
/// <param name="DecidedAt">When the current version was decided on.</param>
/// <param name="DecidedBy">Who decided.</param>
public sealed record PluginApproval(
    string PluginId,
    string Fingerprint,
    PluginApprovalState State,
    string? ApprovedFingerprint,
    IReadOnlyDictionary<string, string>? ApprovedFiles,
    DateTimeOffset FirstSeen,
    DateTimeOffset? DecidedAt,
    OwnerId? DecidedBy);
