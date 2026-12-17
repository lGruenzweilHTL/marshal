using Marshal.Abstractions;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Tools;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Http;
using Marshal.Plugins.Scripting;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// A tool of a plugin. It keeps the plugin as it was approved, so a call never runs newer code.
/// </summary>
internal sealed class PluginTool(PluginEntry plugin, PluginToolManifest tool, IPluginScriptHost scripts, PluginHttpConnector http, IUserProfileProvider profiles) : ITool
{
    private readonly string _namespace = plugin.Checked.Manifest!.Namespace;

    public ToolDescriptor Descriptor { get; } = new()
    {
        Id = new ToolId(plugin.Checked.Manifest!.Namespace, tool.Name),
        Description = tool.Description,
        ParametersSchema = tool.Parameters,
        DefaultTier = tool.Tier,
        UntrustedOutput = !tool.TrustedOutput,
        TaintKind = SourceName(plugin.Id),
        Persists = tool.Persists,
        Fillers = tool.Fillers,
    };

    /// <summary>Name of a plugin as a tool source and as a source of untrusted content.</summary>
    public static string SourceName(string pluginId) => $"plugin:{pluginId}";

    public async Task<Result<ToolOutput>> InvokeAsync(ToolInvocation invocation, CancellationToken cancellationToken)
    {
        Result<UserProfile> profile = await profiles.GetAsync(invocation.Context.OwnerId, cancellationToken);
        if (profile.IsFailure)
            return profile.Error;

        var call = new PluginScriptCall(
            plugin.Id,
            _namespace,
            tool,
            invocation.Arguments,
            plugin.Configuration!.Settings,
            invocation.Context.Language,
            profile.Value.TimeZone,
            http.Open(plugin.Id, _namespace, tool, plugin.Configuration));
        Result<string> result = await scripts.RunAsync(plugin.Checked.Script!, call, cancellationToken);
        return result.IsSuccess ? new ToolOutput(result.Value) : result.Error;
    }
}
