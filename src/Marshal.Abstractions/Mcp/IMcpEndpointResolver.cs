namespace Marshal.Abstractions.Mcp;

/// <summary>
/// Chooses the address an MCP server is reached at, each time a connection is opened. An integration that knows
/// its server (Home Assistant, for example) uses it to pick the right one of several addresses.
/// </summary>
public interface IMcpEndpointResolver
{
    /// <summary>
    /// The address to connect to, or null when this resolver is not responsible for the server and the configured
    /// address stays. Never throws for an unreachable server: it answers with the configured address.
    /// </summary>
    ValueTask<Uri?> ResolveAsync(McpConnectionSettings settings, CancellationToken cancellationToken);
}
