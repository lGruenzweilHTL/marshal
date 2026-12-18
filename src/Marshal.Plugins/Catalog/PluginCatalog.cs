using Marshal.Abstractions;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Plugins;
using Marshal.Core.Configuration;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Microsoft.Extensions.Logging;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// Reads all plugin sources, decides per plugin whether it may run and publishes the result as one snapshot. Files are
/// read into memory once per refresh, and only those bytes are hashed, shown and run, so a later change on disk cannot
/// slip into an approved plugin.
/// </summary>
public sealed partial class PluginCatalog : IPluginCatalog, IDisposable
{
    // Files are often written one after the other; the owner gets one message when that is over.
    private static readonly TimeSpan _quietTime = TimeSpan.FromSeconds(2);

    private readonly IPluginSource[] _sources;
    private readonly IPluginSettingsSource[] _settings;
    private readonly IPluginApprovals _approvals;
    private readonly IPluginScriptHost _scripts;
    private readonly IConfigSecretScanner _scanner;
    private readonly PluginAnnouncer _announcer;
    private readonly TimeProvider _time;
    private readonly ILogger<PluginCatalog> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lock _lock = new();
    private readonly List<IDisposable> _subscriptions = [];
    private readonly HashSet<string> _unannounced = new(StringComparer.Ordinal);
    private readonly ITimer _quiet;
    private Task _pending = Task.CompletedTask;
    private volatile Snapshot _snapshot = new([], []);

    /// <summary>Creates an empty catalog; <see cref="StartAsync"/> fills it.</summary>
    public PluginCatalog(
        IEnumerable<IPluginSource> sources,
        IEnumerable<IPluginSettingsSource> settings,
        IPluginApprovals approvals,
        IPluginScriptHost scripts,
        IConfigSecretScanner scanner,
        PluginAnnouncer announcer,
        TimeProvider time,
        ILogger<PluginCatalog> logger)
    {
        _sources = [.. sources.OrderByDescending(source => source.IsBundled)];
        _settings = [.. settings];
        _approvals = approvals;
        _scripts = scripts;
        _scanner = scanner;
        _announcer = announcer;
        _time = time;
        _logger = logger;
        _quiet = time.CreateTimer(_ => Enqueue(AnnounceAsync), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <inheritdoc />
    public IReadOnlyList<PluginEntry> Plugins => _snapshot.Plugins;

    /// <inheritdoc />
    public IReadOnlyList<PluginProblem> SettingsProblems => _snapshot.SettingsProblems;

    /// <inheritdoc />
    public PluginEntry? Find(string pluginId) => _snapshot.Find(pluginId);

    /// <summary>Loads all plugins and follows changes from then on. Needs the migrated database.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _subscriptions.AddRange(_sources.Select(source => source.OnChange(() => Enqueue(RefreshAsync))));
        _subscriptions.AddRange(_settings.Select(source => source.OnChange(() => Enqueue(RefreshAsync))));
        await RefreshAsync(cancellationToken);
    }

    /// <summary>Completes when every change reported so far is applied.</summary>
    public Task WhenIdleAsync()
    {
        lock (_lock)
            return _pending;
    }

    /// <inheritdoc />
    public async Task<Result<PluginEntry>> DecideAsync(string pluginId, string fingerprint, bool approve, OwnerId actor, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            // The files may have changed a moment ago without an event so far.
            await RefreshCoreAsync(cancellationToken);
            if (Find(pluginId) is not { } entry)
                return new Error("plugin.not_found", $"There is no plugin {pluginId}.", ErrorType.NotFound);
            if (entry.Bundle.IsBundled)
                return new Error("plugin.bundled", $"Plugin {pluginId} is part of Marshal and needs no approval.", ErrorType.Conflict);
            if (entry.Bundle.Fingerprint != fingerprint)
                return new Error("plugin.changed", $"The files of plugin {pluginId} changed after they were reviewed.", ErrorType.Conflict);
            if (entry.State == PluginState.Invalid)
                return new Error("plugin.invalid", $"Plugin {pluginId} has {entry.Problems.Count} problem(s) and cannot be approved; first: {entry.Problems[0]}", ErrorType.Conflict);

            Result<PluginApproval> decided = await _approvals.DecideAsync(pluginId, fingerprint, entry.Bundle.Files, approve, actor, _time.GetUtcNow(), cancellationToken);
            if (decided.IsFailure)
                return decided.Error;

            PluginEntry next = Evaluate(entry.Bundle, entry.Checked, decided.Value);
            _snapshot = _snapshot with { Plugins = [.. _snapshot.Plugins.Select(plugin => ReferenceEquals(plugin, entry) ? next : plugin)] };
            return next;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _subscriptions.ForEach(subscription => subscription.Dispose());
        _quiet.Dispose();
    }

    private void Enqueue(Func<CancellationToken, Task> work)
    {
        lock (_lock)
            _pending = AfterAsync(_pending, work);
    }

    private async Task AfterAsync(Task previous, Func<CancellationToken, Task> work)
    {
        await previous;
        try
        {
            await work(CancellationToken.None);
        }
#pragma warning disable CA1031 // Nobody awaits a change event; the next one tries again.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogRefreshFailed(_logger, exception);
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await RefreshCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        Snapshot previous = _snapshot;
        PluginBundle[] bundles = [.. _sources.SelectMany(source => source.Read())];
        var bundledIds = bundles.Where(bundle => bundle.IsBundled).Select(bundle => bundle.Folder).ToHashSet(StringComparer.Ordinal);
        var entries = new List<PluginEntry>();
        foreach (PluginBundle bundle in bundles)
        {
            PluginEntry? known = previous.Plugins.FirstOrDefault(entry => entry.Id == bundle.Folder && entry.Bundle.IsBundled == bundle.IsBundled);
            if (known is not null && (bundle.Fingerprint is null || known.Bundle.Fingerprint != bundle.Fingerprint))
                known = null;

            CheckedPlugin plugin = known?.Checked ?? Check(bundle, bundledIds);
            PluginApproval? approval = bundle.IsBundled || plugin.Problems.Count > 0
                ? null
                : known?.Approval ?? await SeeAsync(bundle, cancellationToken);
            PluginEntry entry = Evaluate(bundle, plugin, approval);
            if (entry.State == PluginState.Invalid && known is null)
                LogInvalid(_logger, entry.Id, plugin.Problems[0].ToString(), plugin.Problems.Count);
            entries.Add(entry);
        }

        var ids = entries.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
        _snapshot = new Snapshot(entries, [.. _settings.SelectMany(source => source.PluginIds.Where(id => !ids.Contains(id)).Select(id => Unknown(source, id)))]);
    }

    private CheckedPlugin Check(PluginBundle bundle, IReadOnlySet<string> bundledIds)
    {
        try
        {
            return CheckedPlugin.Of(bundle, bundledIds, _scripts, _scanner);
        }
#pragma warning disable CA1031 // Nobody has reviewed these files: whatever they cause must not stop the others or the start.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            LogCheckFailed(_logger, exception, bundle.Folder);
            return new CheckedPlugin(null, null, [], [new PluginProblem(PluginManifest.FileName, null, null, null, "The plugin cannot be checked. The log has the details.")]);
        }
    }

    // Without the database nobody can say whether the version is approved, so it waits.
    private async Task<PluginApproval?> SeeAsync(PluginBundle bundle, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _time.GetUtcNow();
        PluginApproval approval;
        try
        {
            approval = await _approvals.SeeAsync(bundle.Folder, bundle.Fingerprint!, now, cancellationToken);
        }
#pragma warning disable CA1031 // One plugin must not keep the others from loading.
        catch (Exception exception) when (exception is not OperationCanceledException)
#pragma warning restore CA1031
        {
            LogApprovalUnknown(_logger, exception, bundle.Folder);
            return null;
        }

        if (approval.State == PluginApprovalState.Pending && approval.FirstSeen == now)
        {
            lock (_lock)
                _unannounced.Add(bundle.Folder);
            _quiet.Change(_quietTime, Timeout.InfiniteTimeSpan);
        }

        return approval;
    }

    private PluginEntry Evaluate(PluginBundle bundle, CheckedPlugin plugin, PluginApproval? approval)
    {
        PluginConfiguration? configuration = plugin.Manifest is { } manifest
            ? PluginConfiguration.Resolve(manifest, _settings.Select(source => source.Find(bundle.Folder)).FirstOrDefault(values => values is not null))
            : null;
        PluginState state =
            plugin.Problems.Count > 0 || configuration is null ? PluginState.Invalid
            : !bundle.IsBundled && approval?.State != PluginApprovalState.Approved ? approval?.State == PluginApprovalState.Rejected ? PluginState.Rejected : PluginState.Pending
            : !configuration.Enabled ? PluginState.Disabled
            : !configuration.IsComplete ? PluginState.Incomplete
            : PluginState.Active;
        return new PluginEntry(bundle, plugin, approval, configuration, state);
    }

    private async Task AnnounceAsync(CancellationToken cancellationToken)
    {
        string[] ids;
        lock (_lock)
        {
            ids = [.. _unannounced.Order(StringComparer.Ordinal)];
            _unannounced.Clear();
        }

        foreach (string id in ids.Where(id => Find(id)?.State == PluginState.Pending))
            await _announcer.AnnounceAsync(id, cancellationToken);
    }

    private static PluginProblem Unknown(IPluginSettingsSource source, string id)
    {
        PluginUserValues? values = source.Find(id);
        return new PluginProblem(values?.File ?? PluginsFile.FileName, values?.KeyPrefix ?? id, null, null, $"belongs to no plugin; there is no folder plugins/{id}.");
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Reloading the plugins failed; the previous state stays")]
    private static partial void LogRefreshFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Checking plugin {Plugin} failed unexpectedly, so the plugin is rejected")]
    private static partial void LogCheckFailed(ILogger logger, Exception exception, string plugin);

    [LoggerMessage(Level = LogLevel.Error, Message = "The approval of plugin {Plugin} cannot be read, so the plugin stays inactive")]
    private static partial void LogApprovalUnknown(ILogger logger, Exception exception, string plugin);

    [LoggerMessage(Level = LogLevel.Error, Message = "Plugin {Plugin} rejected: {Problem} ({Count} problems)")]
    private static partial void LogInvalid(ILogger logger, string plugin, string problem, int count);

    private sealed record Snapshot(IReadOnlyList<PluginEntry> Plugins, IReadOnlyList<PluginProblem> SettingsProblems)
    {
        // A bundled plugin comes first, so a folder with its id never hides it.
        public PluginEntry? Find(string pluginId) => Plugins.FirstOrDefault(entry => entry.Id == pluginId);
    }
}
