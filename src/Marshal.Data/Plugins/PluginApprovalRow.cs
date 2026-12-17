using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Plugins;

namespace Marshal.Data.Plugins;

/// <summary>
/// The decision about a plugin (<c>plugin_approvals</c>). Instance configuration like the plugin folder: no owner column.
/// </summary>
public sealed class PluginApprovalRow
{
    public required string PluginId { get; init; }

    public required string Fingerprint { get; set; }

    public required PluginApprovalState State { get; set; }

    public string? ApprovedFingerprint { get; set; }

    /// <summary>JSON object of path to text; at most 1 MB, the limit of a plugin.</summary>
    public string? ApprovedFiles { get; set; }

    public required DateTimeOffset FirstSeen { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public OwnerId? DecidedBy { get; set; }
}
