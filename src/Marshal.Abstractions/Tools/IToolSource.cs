namespace Marshal.Abstractions.Tools;

/// <summary>
/// Provides a set of tools: built-in tools, an MCP server or a plugin.
/// </summary>
public interface IToolSource
{
    /// <summary>Name used in error messages (e.g. <c>built-in</c>, an MCP server id, <c>plugin:sunshade</c>).</summary>
    string Name { get; }

    /// <summary>True for tools shipped with Marshal (also those of bundled plugins), which may use reserved namespaces.</summary>
    bool IsBuiltIn { get; }

    /// <summary>
    /// True when the default tiers of the tools count because someone reviewed them: Marshal's own tools and approved
    /// plugins. Tools of other sources need confirmation unless a risk rule says otherwise.
    /// </summary>
    bool TrustsDeclaredTiers => IsBuiltIn;

    /// <summary>Description of every namespace this source's tools use.</summary>
    IReadOnlyList<ToolNamespace> Namespaces { get; }

    /// <summary>The tools currently offered by this source.</summary>
    Task<IReadOnlyList<ITool>> GetToolsAsync(CancellationToken cancellationToken);
}
