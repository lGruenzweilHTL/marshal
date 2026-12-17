using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Tools;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Http;
using Marshal.Plugins.Scripting;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// One tool source per active plugin with tools.
/// </summary>
public sealed class PluginToolSources(IPluginCatalog catalog, IPluginScriptHost scripts, PluginHttpConnector http, IUserProfileProvider profiles) : IToolSourceProvider
{
    public IReadOnlyList<IToolSource> Sources =>
    [
        .. catalog.Plugins
            .Where(plugin => plugin is { State: PluginState.Active, Checked: { Manifest.Tools.Count: > 0, Script: not null }, Configuration: not null })
            .Select(plugin => new Source(plugin, scripts, http, profiles)),
    ];

    private sealed class Source(PluginEntry plugin, IPluginScriptHost scripts, PluginHttpConnector http, IUserProfileProvider profiles) : IToolSource
    {
        private readonly PluginManifest _manifest = plugin.Checked.Manifest!;

        public string Name => PluginTool.SourceName(plugin.Id);

        public bool IsBuiltIn => plugin.Bundle.IsBundled;

        // Only active plugins get here: an admin saw the tiers and approved them.
        public bool TrustsDeclaredTiers => true;

        public IReadOnlyList<ToolNamespace> Namespaces => [new(_manifest.Namespace, _manifest.Description)];

        public Task<IReadOnlyList<ITool>> GetToolsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ITool>>([.. _manifest.Tools.Select(tool => new PluginTool(plugin, tool, scripts, http, profiles))]);
    }
}
