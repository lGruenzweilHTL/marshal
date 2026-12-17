using Marshal.Abstractions.Health;
using Marshal.Abstractions.Tools;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// <c>plugin.pending</c> and <c>plugin.invalid</c> per plugin. An incomplete plugin warns only when a value is wrong, not
/// when one is still missing. <c>plugin.tools_rejected</c> when the tools of an active plugin clash with another source.
/// </summary>
/// <param name="catalog">The plugins.</param>
/// <param name="registry">Resolved late: one of the registry's own tools reads the health warnings.</param>
public sealed class PluginWarnings(IPluginCatalog catalog, Func<IToolRegistry> registry) : IHealthWarningProvider
{
    private const string Link = "/system/config";

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>([.. catalog.Plugins.Select(Condition).OfType<HealthCondition>()]);

    private HealthCondition? Condition(PluginEntry plugin)
    {
        string component = $"plugin:{plugin.Id}";
        if (plugin.State == PluginState.Pending)
        {
            return new HealthCondition(component, "plugin.pending", HealthSeverity.Warning,
                new HealthText($"Das Plugin {plugin.Id} wartet auf Freigabe.", $"The plugin {plugin.Id} waits for approval."), Link);
        }

        if (plugin.State == PluginState.Active && registry().Current.Errors.Any(error => error.Source == plugin.SourceName))
        {
            return new HealthCondition(component, "plugin.tools_rejected", HealthSeverity.Warning,
                new HealthText($"Die Werkzeuge des Plugins {plugin.Id} sind nicht verfügbar, weil ein anderes Werkzeug oder ein MCP-Server den Namen schon verwendet.",
                    $"The tools of the plugin {plugin.Id} are not available, because another tool or an MCP server already uses the name."), Link);
        }

        return plugin.State is PluginState.Invalid or PluginState.Incomplete && plugin.Problems.Count > 0
            ? new HealthCondition(component, "plugin.invalid", HealthSeverity.Warning,
                new HealthText($"Das Plugin {plugin.Id} hat Fehler und ist nicht aktiv.", $"The plugin {plugin.Id} has errors and is not active."), Link)
            : null;
    }
}
