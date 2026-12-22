using System.Net.WebSockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Tests Home Assistant with the address and token of the draft, in this order, each once: it answers (and the certificate is
/// trusted), the token is valid, the token's user is an administrator (websocket <c>auth/current_user</c>; the exposure list
/// needs one), the MCP server integration answers at <c>/api/mcp/assist</c>. Reads the time zone on the way. The first problem
/// is the warning; texts are fixed, never what Home Assistant answered.
/// </summary>
internal sealed class HomeAssistantProbe(SetupHttp http) : ISetupProbe
{
    public async Task<ProbeResult> ProbeAsync(SetupDraft draft, CancellationToken cancellationToken)
    {
        var baseUri = new Uri(draft.HaUrl.TrimEnd('/') + "/");
        string token = draft.Secrets.GetValueOrDefault(SetupWizard.HaToken, "");
        string host = baseUri.Host;

        HttpReply config;
        try
        {
            config = await http.GetAsync(new Uri(baseUri, "api/config"), request => request.Headers.Authorization = new("Bearer", token), cancellationToken);
        }
        catch (HttpRequestException failure) when (failure.InnerException is AuthenticationException)
        {
            return Warn("Home Assistant's certificate is not trusted (a self-signed certificate?). Enter its http:// address instead, for example http://" + host + ":8123.");
        }
        catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            string hint = host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                ? " Containers cannot resolve .local names: enter the IP address of Home Assistant."
                : "";
            return Warn($"Home Assistant at {host} did not answer. Check the address and that it is running.{hint}");
        }

        if (config.Status is 401 or 403)
            return Warn("Home Assistant refused the access token. Create a long-lived access token in your Home Assistant profile and enter it again.");
        if (config.Status is < 200 or >= 300)
            return Warn($"Home Assistant answered with status {config.Status} instead of its configuration. Check the address.");

        string? timeZone = config.Body is { ValueKind: JsonValueKind.Object } body && body.TryGetProperty("time_zone", out JsonElement zone) ? zone.GetString() : null;

        if (await IsAdministratorAsync(baseUri, token, cancellationToken) == false)
            return new ProbeResult(ProbeStatus.Warning, "The token belongs to a user who is not an administrator. Marshal needs an administrator's token to read which entities are exposed.", timeZone);

        if (await McpStatusAsync(baseUri, token, cancellationToken) == 404)
        {
            return new ProbeResult(
                ProbeStatus.Warning,
                "Home Assistant has no MCP server at /api/mcp/assist. Add the integration \"Model Context Protocol\" (older versions call it \"Model Context Protocol Server\") in Settings, Devices & services; its addresses are listed under Settings, System, AI. Not the \"Model Context Protocol Client\". Then Marshal can control your devices.",
                timeZone);
        }

        return new ProbeResult(ProbeStatus.Ok, TimeZone: timeZone);
    }

    private static ProbeResult Warn(string message) => new(ProbeStatus.Warning, message);

    // True or false when Home Assistant says so; null when it could not be asked (a proxy without websockets): then nothing is claimed.
    private async Task<bool?> IsAdministratorAsync(Uri baseUri, string token, CancellationToken cancellationToken)
    {
        Uri uri = new UriBuilder(new Uri(baseUri, "api/websocket")) { Scheme = baseUri.Scheme == "https" ? "wss" : "ws" }.Uri;
        try
        {
            using ClientWebSocket socket = await http.ConnectSocketAsync(uri, cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(http.Timeout);
            if (await ReceiveAsync(socket, timeout.Token) is not { } hello || hello.GetProperty("type").GetString() != "auth_required")
                return null;

            await SendAsync(socket, new { type = "auth", access_token = token }, timeout.Token);
            if (await ReceiveAsync(socket, timeout.Token) is not { } auth || auth.GetProperty("type").GetString() != "auth_ok")
                return null;

            await SendAsync(socket, new { id = 1, type = "auth/current_user" }, timeout.Token);
            JsonElement? user = await ReceiveAsync(socket, timeout.Token);
            if (user is not { } reply || !reply.TryGetProperty("result", out JsonElement result) || !result.TryGetProperty("is_admin", out JsonElement admin))
                return null;

            return admin.GetBoolean();
        }
        catch (Exception failure) when (failure is HttpRequestException or WebSocketException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<int?> McpStatusAsync(Uri baseUri, string token, CancellationToken cancellationToken)
    {
        try
        {
            // A GET on the MCP address answers 405 when the integration is there (it only takes POST); 404 when it is not.
            HttpReply reply = await http.GetAsync(new Uri(baseUri, "api/mcp/assist"), request => request.Headers.Authorization = new("Bearer", token), cancellationToken);
            return reply.Status;
        }
        catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private static Task SendAsync(ClientWebSocket socket, object message, CancellationToken cancellationToken) =>
        socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message))), WebSocketMessageType.Text, true, cancellationToken);

    private static async Task<JsonElement?> ReceiveAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        byte[] buffer = new byte[8192];
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
                return null;
            stream.Write(buffer, 0, result.Count);
        }
        while (!result.EndOfMessage);

        return JsonDocument.Parse(stream.ToArray()).RootElement.Clone();
    }
}
