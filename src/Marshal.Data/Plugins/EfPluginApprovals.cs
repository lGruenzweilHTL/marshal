using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Plugins;
using Microsoft.EntityFrameworkCore;

namespace Marshal.Data.Plugins;

/// <summary>
/// <see cref="IPluginApprovals"/> on <c>plugin_approvals</c>. The table has no owner filter, so the plugin catalog reads
/// it without an execution context.
/// </summary>
public sealed class EfPluginApprovals(IDbContextFactory<MarshalDbContext> contexts) : IPluginApprovals
{
    /// <inheritdoc />
    public async Task<PluginApproval> SeeAsync(string pluginId, string fingerprint, DateTimeOffset at, CancellationToken cancellationToken)
    {
        await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
        PluginApprovalRow? row = await db.PluginApprovals.SingleOrDefaultAsync(row => row.PluginId == pluginId, cancellationToken);
        if (row is null)
        {
            row = new PluginApprovalRow { PluginId = pluginId, Fingerprint = fingerprint, State = PluginApprovalState.Pending, FirstSeen = at };
            db.PluginApprovals.Add(row);
        }
        else if (row.Fingerprint != fingerprint)
        {
            row.Fingerprint = fingerprint;
            row.State = fingerprint == row.ApprovedFingerprint ? PluginApprovalState.Approved : PluginApprovalState.Pending;
            row.FirstSeen = at;
            row.DecidedAt = null;
            row.DecidedBy = null;
        }

        await db.SaveChangesAsync(cancellationToken);
        return ToApproval(row);
    }

    /// <inheritdoc />
    public async Task<Result<PluginApproval>> DecideAsync(
        string pluginId, string fingerprint, IReadOnlyDictionary<string, string> files, bool approve, OwnerId actor, DateTimeOffset at, CancellationToken cancellationToken)
    {
        await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
        PluginApprovalRow? row = await db.PluginApprovals.SingleOrDefaultAsync(row => row.PluginId == pluginId, cancellationToken);
        if (row is null)
            return new Error("plugin.not_found", $"No plugin {pluginId} is known.", ErrorType.NotFound);

        if (row.Fingerprint != fingerprint)
            return new Error("plugin.changed", $"The files of plugin {pluginId} changed after they were reviewed.", ErrorType.Conflict);

        if (approve)
        {
            row.State = PluginApprovalState.Approved;
            row.ApprovedFingerprint = fingerprint;
            row.ApprovedFiles = JsonSerializer.Serialize(files);
        }
        else
        {
            if (row.ApprovedFingerprint == fingerprint)
            {
                row.ApprovedFingerprint = null;
                row.ApprovedFiles = null;
            }

            row.State = PluginApprovalState.Rejected;
        }

        row.DecidedAt = at;
        row.DecidedBy = actor;
        await db.SaveChangesAsync(cancellationToken);
        return ToApproval(row);
    }

    private static PluginApproval ToApproval(PluginApprovalRow row) => new(
        row.PluginId,
        row.Fingerprint,
        row.State,
        row.ApprovedFingerprint,
        row.ApprovedFiles is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(row.ApprovedFiles),
        row.FirstSeen,
        row.DecidedAt,
        row.DecidedBy);
}
