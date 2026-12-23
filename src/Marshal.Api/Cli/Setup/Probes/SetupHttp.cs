using System.Text.Json;

namespace Marshal.Api.Cli.Setup;

/// <summary>An HTTP answer: its status and, when the body is JSON, the body.</summary>
internal sealed record HttpReply(int Status, JsonElement? Body);

/// <summary>
/// The HTTP access of the probes: one message handler (a test sends every connection to a fake server) and a short timeout for
/// each request. Redirects are not followed; no probe sends more than it needs.
/// </summary>
internal sealed class SetupHttp(HttpMessageHandler handler)
{
    /// <summary>The longest one request may take, body included.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(5);

    public HttpMessageHandler Handler => handler;

    /// <summary>
    /// The same access for a server whose certificate is pinned by its SHA-256 fingerprint (64 hex digits): the Proxmox node's
    /// self-signed certificate. Tests leave it empty and every connection goes to <see cref="Handler"/>.
    /// </summary>
    public SetupHttp Pinned(string fingerprint) => PinnedHandler is null ? this : new SetupHttp(PinnedHandler(fingerprint)) { Timeout = Timeout };

    /// <summary>Builds the handler of <see cref="Pinned"/>.</summary>
    public Func<string, HttpMessageHandler>? PinnedHandler { get; init; }

    /// <summary>The handler of a real run.</summary>
    public static SetupHttp Create() => new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) })
    {
        PinnedHandler = fingerprint => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            SslOptions = { RemoteCertificateValidationCallback = (_, certificate, _, _) => certificate is not null && Convert.ToHexString(certificate.GetCertHash(System.Security.Cryptography.HashAlgorithmName.SHA256)).Equals(fingerprint, StringComparison.OrdinalIgnoreCase) },
        },
    };

    /// <summary>
    /// A GET request. Throws <see cref="HttpRequestException"/> when the server cannot be reached (or its certificate is not
    /// trusted) and <see cref="OperationCanceledException"/> after <see cref="Timeout"/>.
    /// </summary>
    public Task<HttpReply> GetAsync(Uri uri, Action<HttpRequestMessage>? configure, CancellationToken cancellationToken) =>
        SendAsync(HttpMethod.Get, uri, configure, cancellationToken);

    /// <summary>
    /// The same with another method (a CalDAV probe sends PROPFIND). Only the status and a JSON body are returned: a body
    /// that is no JSON (XML) is not parsed.
    /// </summary>
    public async Task<HttpReply> SendAsync(HttpMethod method, Uri uri, Action<HttpRequestMessage>? configure, CancellationToken cancellationToken)
    {
        using var invoker = new HttpMessageInvoker(handler, disposeHandler: false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        using var request = new HttpRequestMessage(method, uri);
        configure?.Invoke(request);
        using HttpResponseMessage response = await invoker.SendAsync(request, timeout.Token);
        if (!response.IsSuccessStatusCode)
            return new HttpReply((int)response.StatusCode, null);

        try
        {
            using JsonDocument document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token), cancellationToken: timeout.Token);
            return new HttpReply((int)response.StatusCode, document.RootElement.Clone());
        }
        catch (JsonException)
        {
            return new HttpReply((int)response.StatusCode, null);
        }
    }

    /// <summary>Opens a websocket (over the same handler) that ends after <see cref="Timeout"/>.</summary>
    public async Task<System.Net.WebSockets.ClientWebSocket> ConnectSocketAsync(Uri uri, CancellationToken cancellationToken)
    {
        var socket = new System.Net.WebSockets.ClientWebSocket();
        try
        {
            using var invoker = new HttpMessageInvoker(handler, disposeHandler: false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(Timeout);
            await socket.ConnectAsync(uri, invoker, timeout.Token);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
