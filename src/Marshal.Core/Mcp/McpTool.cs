using Marshal.Abstractions;
using Marshal.Abstractions.Tools;

namespace Marshal.Core.Mcp;

/// <summary>
/// One tool of an MCP server; calls go through the source's current connection.
/// </summary>
internal sealed class McpTool(McpToolSource source, ToolDescriptor descriptor, string name, string fingerprint, string? appResourceUri = null) : ITool
{
    public ToolDescriptor Descriptor => descriptor;

    public ToolPinState PinState => source.PinStateOf(name);

    // The latest listing's, so an instance held by an older registry snapshot sees a redefinition too.
    public string? DefinitionFingerprint => source.FingerprintOf(name) ?? ListedFingerprint;

    /// <summary>Fingerprint of the definition this instance was listed with.</summary>
    public string ListedFingerprint => fingerprint;

    /// <summary>The tool name as the server reports it.</summary>
    public string Name => name;

    /// <summary>The <c>ui://</c> resource the tool's MCP Apps metadata names; null when none or the server has no <c>apps</c>.</summary>
    public string? AppResourceUri => appResourceUri;

    public Task<Result<ToolOutput>> InvokeAsync(ToolInvocation invocation, CancellationToken cancellationToken) =>
        source.CallAsync(name, invocation.Arguments, invocation.Context, cancellationToken, appResourceUri);
}
