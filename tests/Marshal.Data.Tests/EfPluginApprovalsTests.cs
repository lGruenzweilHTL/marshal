using Marshal.Abstractions;
using Marshal.Abstractions.Plugins;
using Marshal.Data.Plugins;
using Marshal.Testing;
using Microsoft.EntityFrameworkCore;

namespace Marshal.Data.Tests;

public sealed class EfPluginApprovalsTests
{
    private static readonly DateTimeOffset _now = new(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);
    private static readonly Dictionary<string, string> _files = new() { ["plugin.yaml"] = "id: sunshade\n", ["plugin.js"] = "export function ä() {}\n" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Table_HasNoOwnerColumn()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using MarshalDbContext context = database.CreateContext();

        Microsoft.EntityFrameworkCore.Metadata.IEntityType entity = context.Model.FindEntityType(typeof(PluginApprovalRow))!;

        Assert.Equal("plugin_approvals", entity.GetTableName());
        Assert.Equal(
            ["approved_files", "approved_fingerprint", "decided_at", "decided_by", "fingerprint", "first_seen", "plugin_id", "state"],
            entity.GetProperties().Select(property => property.GetColumnName()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task See_NewPlugin_IsPendingOnce()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        database.Accessor.Current = null;
        var approvals = new EfPluginApprovals(database.Factory);

        PluginApproval first = await approvals.SeeAsync("sunshade", "f1", _now, Ct);
        PluginApproval again = await approvals.SeeAsync("sunshade", "f1", _now.AddDays(1), Ct);

        Assert.Equal(new PluginApproval("sunshade", "f1", PluginApprovalState.Pending, null, null, _now, null, null), first);
        Assert.Equal(first, again);
    }

    [Fact]
    public async Task Approve_KeepsFilesAndActor()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        var approvals = new EfPluginApprovals(database.Factory);
        await approvals.SeeAsync("sunshade", "f1", _now, Ct);

        Result<PluginApproval> decided = await Approve(approvals, "f1");

        PluginApproval stored = await approvals.SeeAsync("sunshade", "f1", _now.AddDays(1), Ct);
        Assert.Equal((PluginApprovalState.Approved, "f1", TestExecutionContext.OwnerA, _now), (decided.Value.State, decided.Value.ApprovedFingerprint, decided.Value.DecidedBy, decided.Value.DecidedAt));
        Assert.Equal((PluginApprovalState.Approved, "f1"), (stored.State, stored.ApprovedFingerprint));
        Assert.Equal(_files, stored.ApprovedFiles);
    }

    [Fact]
    public async Task Update_WaitsAgainAndKeepsTheApprovedFiles()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        var approvals = new EfPluginApprovals(database.Factory);
        await approvals.SeeAsync("sunshade", "f1", _now, Ct);
        await Approve(approvals, "f1");

        PluginApproval update = await approvals.SeeAsync("sunshade", "f2", _now.AddDays(1), Ct);

        Assert.Equal((PluginApprovalState.Pending, "f2", "f1", _now.AddDays(1), null), (update.State, update.Fingerprint, update.ApprovedFingerprint, update.FirstSeen, update.DecidedAt));
        Assert.Equal(_files, update.ApprovedFiles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApprovedContentRestored_IsApprovedAgain(bool updateRejected)
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        var approvals = new EfPluginApprovals(database.Factory);
        await approvals.SeeAsync("sunshade", "f1", _now, Ct);
        await Approve(approvals, "f1");
        await approvals.SeeAsync("sunshade", "f2", _now, Ct);
        if (updateRejected)
            Assert.Equal(PluginApprovalState.Rejected, (await Reject(approvals, "f2")).Value.State);

        Assert.Equal(PluginApprovalState.Approved, (await approvals.SeeAsync("sunshade", "f1", _now, Ct)).State);
    }

    [Fact]
    public async Task Rejected_WaitsAgainOnlyAfterAChange()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        var approvals = new EfPluginApprovals(database.Factory);
        await approvals.SeeAsync("sunshade", "f1", _now, Ct);
        await Reject(approvals, "f1");

        Assert.Equal(PluginApprovalState.Rejected, (await approvals.SeeAsync("sunshade", "f1", _now, Ct)).State);
        Assert.Equal(PluginApprovalState.Pending, (await approvals.SeeAsync("sunshade", "f2", _now, Ct)).State);
    }

    [Fact]
    public async Task Withdrawn_TheSameContentDoesNotBecomeActiveAgain()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        var approvals = new EfPluginApprovals(database.Factory);
        await approvals.SeeAsync("sunshade", "f1", _now, Ct);
        await Approve(approvals, "f1");

        Result<PluginApproval> withdrawn = await Reject(approvals, "f1");
        await approvals.SeeAsync("sunshade", "f2", _now, Ct);

        Assert.Equal((PluginApprovalState.Rejected, null, null), (withdrawn.Value.State, withdrawn.Value.ApprovedFingerprint, withdrawn.Value.ApprovedFiles));
        Assert.Equal(PluginApprovalState.Pending, (await approvals.SeeAsync("sunshade", "f1", _now, Ct)).State);
    }

    [Fact]
    public async Task Decide_StaleFingerprintOrUnknownPlugin_Fails()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        var approvals = new EfPluginApprovals(database.Factory);
        await approvals.SeeAsync("sunshade", "f1", _now, Ct);
        await approvals.SeeAsync("sunshade", "f2", _now, Ct);

        Error stale = (await Approve(approvals, "f1")).Error;

        Assert.Equal(("plugin.changed", ErrorType.Conflict), (stale.Code, stale.Type));
        Assert.Equal(PluginApprovalState.Pending, (await approvals.SeeAsync("sunshade", "f2", _now, Ct)).State);
        Assert.Equal("plugin.not_found", (await approvals.DecideAsync("blinds", "f1", _files, true, TestExecutionContext.OwnerA, _now, Ct)).Error.Code);
    }

    private static Task<Result<PluginApproval>> Approve(EfPluginApprovals approvals, string fingerprint) =>
        approvals.DecideAsync("sunshade", fingerprint, _files, true, TestExecutionContext.OwnerA, _now, Ct);

    private static Task<Result<PluginApproval>> Reject(EfPluginApprovals approvals, string fingerprint) =>
        approvals.DecideAsync("sunshade", fingerprint, _files, false, TestExecutionContext.OwnerA, _now, Ct);
}
