using System.Net;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.Mcp;

namespace Marshal.Integrations.HomeAssistant;

/// <summary>
/// Picks the address of Home Assistant's MCP server. Marshal configures <c>…/api/mcp/assist</c>, which offers only
/// the entities exposed to Assist. When a Home Assistant answers 404 there, the main address <c>…/api/mcp</c> is
/// used instead and a health warning recommends updating Home Assistant; the risk resolver then treats calls
/// without a recognizable target as unresolved. The address is chosen on every connection, so an update of Home
/// Assistant is picked up at the next reconnect. A server that cannot be reached keeps the configured address. Only the server with the id <c>ha</c> is handled.
/// </summary>
public sealed class HaMcpEndpointResolver(IHttpClientFactory httpClients) : IMcpEndpointResolver, IHaMcpAccess, IHealthWarningProvider
{
    /// <summary>Name of the <see cref="HttpClient"/> that probes the address.</summary>
    public const string HttpClientName = "ha-mcp-endpoint";

    /// <summary>Health code of the fallback to the main address.</summary>
    public const string WarningCode = "ha.mcp_not_exposed_only";

    private const string HomeAssistantServerId = "ha";
    private const string MainPath = "/api/mcp";
    private const string ExposedOnlyPath = "/api/mcp/assist";
    private static readonly TimeSpan _probeTimeout = TimeSpan.FromSeconds(10);

    private volatile bool _exposedOnly;
    private volatile bool _fellBack;

    public bool ExposedOnly => _exposedOnly;

    public async ValueTask<Uri?> ResolveAsync(McpConnectionSettings settings, CancellationToken cancellationToken)
    {
        // The state belongs to the server `ha` (the namespace the risk resolver handles); any other server, even
        // one at the same kind of address, must not change it.
        if (settings.Server.Id != HomeAssistantServerId || settings.Server.Url is not { } configured)
            return null;

        string path = configured.AbsolutePath.TrimEnd('/');
        if (path.EndsWith(MainPath, StringComparison.Ordinal))
        {
            _exposedOnly = false;
            _fellBack = false;
            return configured;
        }

        if (!path.EndsWith(ExposedOnlyPath, StringComparison.Ordinal))
            return null;

        switch (await ProbeAsync(configured, settings.Headers, cancellationToken))
        {
            case HttpStatusCode.NotFound:
                _exposedOnly = false;
                _fellBack = true;
                return new UriBuilder(configured) { Path = path[..^"/assist".Length] }.Uri;
            case null:
                _exposedOnly = false;
                return configured;
            default:
                _exposedOnly = true;
                _fellBack = false;
                return configured;
        }
    }

    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>(!_fellBack ? [] :
        [
            new HealthCondition("ha", WarningCode, HealthSeverity.Warning, new HealthText(
                "Dein Home Assistant kennt die MCP-Adresse nur für freigegebene Entitäten nicht. Marshal nutzt die Hauptadresse und fragt bei unklaren Aufrufen nach. Aktualisiere Home Assistant.",
                "Your Home Assistant does not offer the MCP address for exposed entities only. Marshal uses the main address and asks for confirmation when a call is unclear. Update Home Assistant.")),
        ]);

    /// <summary>The status code the address answers with, or null when it could not be reached.</summary>
    private async Task<HttpStatusCode?> ProbeAsync(Uri address, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_probeTimeout);
        try
        {
            using HttpClient client = httpClients.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            foreach ((string name, string value) in headers)
                request.Headers.TryAddWithoutValidation(name, value);

            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return response.StatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}
