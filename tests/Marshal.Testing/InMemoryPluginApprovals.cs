using System.Collections.Concurrent;
using Marshal.Abstractions;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Plugins;

namespace Marshal.Testing;

/// <summary>
/// Plugin approvals in a dictionary, with the decision rules of the EF store.
/// </summary>
public sealed class InMemoryPluginApprovals : IPluginApprovals
{
    public ConcurrentDictionary<string, PluginApproval> Stored { get; } = new();

    /// <summary>Thrown by the next <see cref="SeeAsync"/>.</summary>
    public Exception? Failure { get; set; }

    public Task<PluginApproval> SeeAsync(string pluginId, string fingerprint, DateTimeOffset at, CancellationToken cancellationToken)
    {
        if (Failure is { } failure)
            return Task.FromException<PluginApproval>(failure);

        PluginApproval approval = Stored.GetValueOrDefault(pluginId) ?? new PluginApproval(pluginId, fingerprint, PluginApprovalState.Pending, null, null, at, null, null);
        if (approval.Fingerprint != fingerprint)
        {
            PluginApprovalState state = fingerprint == approval.ApprovedFingerprint ? PluginApprovalState.Approved : PluginApprovalState.Pending;
            approval = approval with { Fingerprint = fingerprint, State = state, FirstSeen = at, DecidedAt = null, DecidedBy = null };
        }

        Stored[pluginId] = approval;
        return Task.FromResult(approval);
    }

    public Task<Result<PluginApproval>> DecideAsync(
        string pluginId, string fingerprint, IReadOnlyDictionary<string, string> files, bool approve, OwnerId actor, DateTimeOffset at, CancellationToken cancellationToken)
    {
        if (!Stored.TryGetValue(pluginId, out PluginApproval? approval))
            return Task.FromResult<Result<PluginApproval>>(new Error("plugin.not_found", "Not found.", ErrorType.NotFound));
        if (approval.Fingerprint != fingerprint)
            return Task.FromResult<Result<PluginApproval>>(new Error("plugin.changed", "Changed.", ErrorType.Conflict));

        approval = approval with { State = approve ? PluginApprovalState.Approved : PluginApprovalState.Rejected, DecidedAt = at, DecidedBy = actor };
        if (approve)
            approval = approval with { ApprovedFingerprint = fingerprint, ApprovedFiles = files };
        else if (approval.ApprovedFingerprint == fingerprint)
            approval = approval with { ApprovedFingerprint = null, ApprovedFiles = null };

        Stored[pluginId] = approval;
        return Task.FromResult<Result<PluginApproval>>(approval);
    }
}
