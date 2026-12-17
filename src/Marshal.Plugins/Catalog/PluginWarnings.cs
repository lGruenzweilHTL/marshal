using Marshal.Abstractions.Health;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// <c>plugin.pending</c> and <c>plugin.invalid</c> per plugin. An incomplete plugin warns only when a value is wrong, not
/// when one is still missing.
/// </summary>
public sealed class PluginWarnings(IPluginCatalog catalog) : IHealthWarningProvider
{
    private const string Link = "/system/config";

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>([.. catalog.Plugins.Select(Condition).OfType<HealthCondition>()]);

    private static HealthCondition? Condition(PluginEntry plugin)
    {
        string component = $"plugin:{plugin.Id}";
        if (plugin.State == PluginState.Pending)
        {
            return new HealthCondition(component, "plugin.pending", HealthSeverity.Warning,
                new HealthText($"Das Plugin {plugin.Id} wartet auf Freigabe.", $"The plugin {plugin.Id} waits for approval."), Link);
        }

        return plugin.State is PluginState.Invalid or PluginState.Incomplete && plugin.Problems.Count > 0
            ? new HealthCondition(component, "plugin.invalid", HealthSeverity.Warning,
                new HealthText($"Das Plugin {plugin.Id} hat Fehler und ist nicht aktiv.", $"The plugin {plugin.Id} has errors and is not active."), Link)
            : null;
    }
}
