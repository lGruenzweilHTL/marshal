using System.Collections.Concurrent;
using System.Security.Cryptography;
using Marshal.Abstractions.Secrets;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Microsoft.Extensions.Logging;

namespace Marshal.Plugins.Http;

/// <summary>
/// Opens the HTTP client of each plugin call and keeps the connections behind them, one pool per server and certificate.
/// </summary>
public sealed class PluginHttpConnector(PluginLimits limits, ISecretStore secrets, TimeProvider time, ILogger<PluginHttpConnector> logger) : IDisposable
{
    private readonly ConcurrentDictionary<(string Server, string? Fingerprint), Lazy<HttpMessageInvoker>> _invokers = new();

    /// <summary>The client for one call of <paramref name="tool"/>.</summary>
    public IPluginHttp Open(string pluginId, string @namespace, PluginToolManifest tool, PluginConfiguration configuration) =>
        new PluginHttpClient(pluginId, @namespace, tool, configuration, limits, secrets, Invoker, time, logger);

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (Lazy<HttpMessageInvoker> invoker in _invokers.Values)
        {
            invoker.Value.Dispose();
        }
    }

    private HttpMessageInvoker Invoker(PluginConnectionConfiguration connection) =>
        _invokers.GetOrAdd(
            (connection.Url.GetLeftPart(UriPartial.Authority), connection.CertificateFingerprint),
            key => new Lazy<HttpMessageInvoker>(() => new HttpMessageInvoker(Handler(key.Fingerprint)))).Value;

    private static SocketsHttpHandler Handler(string? pinned)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        if (pinned is not null)
        {
            handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                certificate is not null && Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData())) == pinned;
        }

        return handler;
    }
}
