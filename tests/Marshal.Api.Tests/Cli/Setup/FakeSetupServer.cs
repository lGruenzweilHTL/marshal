using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>
/// A server on a loopback port for the setup probes: Home Assistant (REST, websocket, MCP address) and the model servers. A
/// probe reaches it through <see cref="Handler"/>, which sends every connection to this port whatever the host of the URL is
/// (so <c>host.docker.internal</c> and <c>nas.local</c> work in tests), and over TLS with a self-signed certificate that the probe
/// must not trust.
/// </summary>
internal sealed class FakeSetupServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly List<string> _requests = [];

    private FakeSetupServer(WebApplication app, int port, bool https)
    {
        _app = app;
        Port = port;
        Https = https;
    }

    public int Port { get; }

    public bool Https { get; }

    /// <summary>Every request as <c>METHOD /path</c>, in order (websocket upgrades included).</summary>
    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_requests)
                return [.. _requests];
        }
    }

    /// <summary>A handler whose connections all go to this server.</summary>
    public HttpMessageHandler Handler => ConnectTo(Port);

    /// <summary>A handler that sends every connection to a port nobody listens on.</summary>
    public static HttpMessageHandler Closed() => ConnectTo(ClosedPort());

    public static async Task<FakeSetupServer> StartAsync(Action<WebApplication> map, bool https = false)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen =>
        {
            if (https)
                listen.UseHttps(SelfSigned());
        }));
        WebApplication app = builder.Build();
        FakeSetupServer? server = null;
        app.Use(async (context, next) =>
        {
            lock (server!._requests)
                server._requests.Add($"{context.Request.Method} {context.Request.Path}");
            await next();
        });
        app.UseWebSockets();
        map(app);
        await app.StartAsync();
        int port = new Uri(app.Urls.First()).Port;
        server = new FakeSetupServer(app, port, https);
        return server;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    /// <summary>Writes a JSON body.</summary>
    public static Task Json(HttpContext context, object body, int status = 200)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(JsonSerializer.Serialize(body));
    }

    /// <summary>
    /// Home Assistant's websocket: <c>auth_required</c>, then the token is checked, then <c>auth/current_user</c> answers
    /// <paramref name="isAdmin"/>.
    /// </summary>
    public static void MapHomeAssistantSocket(WebApplication app, string token, bool isAdmin)
    {
        app.Map("/api/websocket", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = 400;
                return;
            }

            using System.Net.WebSockets.WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
            await Send(socket, new { type = "auth_required", ha_version = "2026.12.3" });
            JsonElement auth = await Receive(socket);
            if (auth.GetProperty("access_token").GetString() != token)
            {
                await Send(socket, new { type = "auth_invalid", message = "Invalid access token" });
                return;
            }

            await Send(socket, new { type = "auth_ok", ha_version = "2026.12.3" });
            JsonElement request = await Receive(socket);
            await Send(socket, new { id = request.GetProperty("id").GetInt32(), type = "result", success = true, result = new { id = "u1", name = "Owner", is_owner = isAdmin, is_admin = isAdmin } });
        });
    }

    private static async Task Send(System.Net.WebSockets.WebSocket socket, object message) =>
        await socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message)), System.Net.WebSockets.WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonElement> Receive(System.Net.WebSockets.WebSocket socket)
    {
        byte[] buffer = new byte[8192];
        System.Net.WebSockets.WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, CancellationToken.None);
        return JsonDocument.Parse(buffer.AsMemory(0, result.Count)).RootElement.Clone();
    }

    private static SocketsHttpHandler ConnectTo(int port) => new()
    {
        ConnectCallback = async (_, cancellationToken) =>
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    private static int ClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static X509Certificate2 SelfSigned()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=fake-ha", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
    }
}
