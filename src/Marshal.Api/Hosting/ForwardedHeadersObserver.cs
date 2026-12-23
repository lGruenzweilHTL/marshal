using System.Net;

namespace Marshal.Api.Hosting;

/// <summary>The first request that carried forwarded headers from a peer that is not trusted. Peer address only, never header values.</summary>
public sealed record ForwardedHeadersSighting(IPAddress Peer, DateTimeOffset At);

/// <summary>Remembers which untrusted peers sent forwarded headers (and were therefore ignored).</summary>
public interface IForwardedHeadersObserver
{
    /// <summary>The peers seen so far, oldest first; at most a few, so a scan cannot grow it.</summary>
    IReadOnlyList<ForwardedHeadersSighting> Sightings { get; }

    void Record(IPAddress peer);
}

internal sealed partial class ForwardedHeadersObserver(TimeProvider time, ILogger<ForwardedHeadersObserver> logger) : IForwardedHeadersObserver
{
    /// <summary>More peers than this are only counted in the log once, so a scan cannot flood the log or memory.</summary>
    private const int MaxPeers = 8;

    private readonly Lock gate = new();
    private readonly List<ForwardedHeadersSighting> sightings = [];
    private bool overflowLogged;

    public IReadOnlyList<ForwardedHeadersSighting> Sightings
    {
        get
        {
            lock (gate)
                return [.. sightings];
        }
    }

    public void Record(IPAddress peer)
    {
        lock (gate)
        {
            if (sightings.Any(sighting => sighting.Peer.Equals(peer)))
                return;
            if (sightings.Count >= MaxPeers)
            {
                if (!overflowLogged)
                {
                    overflowLogged = true;
                    LogMoreUntrustedPeers(MaxPeers);
                }

                return;
            }

            sightings.Add(new ForwardedHeadersSighting(peer, time.GetUtcNow()));
        }

        LogUntrustedPeer(peer.ToString());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Forwarded headers from {Peer} were ignored because that address is not trusted. If it is your reverse proxy, add it to http.trustedProxies.")]
    private partial void LogUntrustedPeer(string peer);

    [LoggerMessage(Level = LogLevel.Warning, Message = "More than {Count} untrusted peers sent forwarded headers; further addresses are not logged. Check http.trustedProxies.")]
    private partial void LogMoreUntrustedPeers(int count);
}

/// <summary>Runs before <c>UseForwardedHeaders</c> and records forwarded headers sent by a peer the middleware will not trust.</summary>
internal sealed class ForwardedHeadersObserverMiddleware(RequestDelegate next, ForwardedHeadersOptions options, IForwardedHeadersObserver observer)
{
    private static readonly string[] Headers = ["X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host"];

    public Task InvokeAsync(HttpContext context)
    {
        IPAddress? peer = context.Connection.RemoteIpAddress;
        if (peer is not null && !IsTrusted(peer) && Headers.Any(header => context.Request.Headers.ContainsKey(header)))
            observer.Record(peer);
        return next(context);
    }

    private bool IsTrusted(IPAddress peer)
    {
        if (peer.IsIPv4MappedToIPv6)
            peer = peer.MapToIPv4();
        return IPAddress.IsLoopback(peer) || options.KnownProxies.Contains(peer) || options.KnownIPNetworks.Any(network => network.Contains(peer));
    }
}
