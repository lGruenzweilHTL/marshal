using System.Net;

namespace Marshal.Api.Hosting;

/// <summary>The first request that carried forwarded headers from a peer that is not trusted. Peer address only, never header values.</summary>
public sealed record ForwardedHeadersSighting(IPAddress Peer, DateTimeOffset At);

/// <summary>Remembers whether forwarded headers arrived from an untrusted peer (and were therefore ignored).</summary>
public interface IForwardedHeadersObserver
{
    ForwardedHeadersSighting? FirstSighting { get; }

    void Record(IPAddress peer);
}

internal sealed class ForwardedHeadersObserver(TimeProvider time) : IForwardedHeadersObserver
{
    private ForwardedHeadersSighting? first;

    public ForwardedHeadersSighting? FirstSighting => Volatile.Read(ref first);

    public void Record(IPAddress peer) =>
        Interlocked.CompareExchange(ref first, new ForwardedHeadersSighting(peer, time.GetUtcNow()), null);
}

/// <summary>Runs before <c>UseForwardedHeaders</c> and records forwarded headers sent by a peer the middleware will not trust.</summary>
internal sealed class ForwardedHeadersObserverMiddleware(RequestDelegate next, ForwardedHeadersOptions options, IForwardedHeadersObserver observer)
{
    private static readonly string[] Headers = ["X-Forwarded-For", "X-Forwarded-Proto", "X-Forwarded-Host"];

    public Task InvokeAsync(HttpContext context)
    {
        IPAddress? peer = context.Connection.RemoteIpAddress;
        if (peer is not null && observer.FirstSighting is null && !IsTrusted(peer) && Headers.Any(header => context.Request.Headers.ContainsKey(header)))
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
