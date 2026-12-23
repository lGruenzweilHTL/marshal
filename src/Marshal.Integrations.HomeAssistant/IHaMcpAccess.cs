namespace Marshal.Integrations.HomeAssistant;

/// <summary>
/// What Marshal knows about the address its Home Assistant MCP server uses. Decides how calls without a target
/// are classified: through the exposed-only address a tool can only act on exposed entities, through the main
/// address it can act on anything.
/// </summary>
public interface IHaMcpAccess
{
    /// <summary>
    /// True only when the connection was confirmed to use the address that offers exposed entities only. False
    /// when it uses the main address, when the server could not be reached yet, or when nothing is known.
    /// </summary>
    bool ExposedOnly { get; }
}
