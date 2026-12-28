using System.Net;
using System.Net.Sockets;

namespace Marshal.Integrations.FreshRss;

/// <summary>
/// The HTTP handler of the article fetcher: it connects to public addresses only. The check sits in the connect step, on
/// the resolved addresses, so it covers redirects and DNS rebinding: the connection goes to the address that was checked.
/// </summary>
internal static class PublicAddresses
{
    /// <param name="resolve">Name resolution; DNS when null.</param>
    /// <param name="allows">Which addresses may be connected to; only tests replace <see cref="IsPublic"/>.</param>
    public static SocketsHttpHandler CreateHandler(Func<string, CancellationToken, Task<IPAddress[]>>? resolve = null, Func<IPAddress, bool>? allows = null) => new()
    {
        MaxAutomaticRedirections = 5,
        // Through a proxy the connect step would see the proxy's address, not the article's.
        UseProxy = false,
        ConnectCallback = (context, cancellationToken) => ConnectAsync(context.DnsEndPoint, resolve ?? Dns.GetHostAddressesAsync, allows ?? IsPublic, cancellationToken),
    };

    private static async ValueTask<Stream> ConnectAsync(DnsEndPoint target, Func<string, CancellationToken, Task<IPAddress[]>> resolve, Func<IPAddress, bool> allows, CancellationToken cancellationToken)
    {
        IPAddress[] addresses = IPAddress.TryParse(target.Host, out IPAddress? literal) ? [literal] : await resolve(target.Host, cancellationToken);
        // One non-public address refuses the name: which one a later connection picks is not ours to choose.
        if (addresses.Length == 0 || !addresses.All(allows))
            throw new HttpRequestException($"{target.Host} does not have a public address");

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, target.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// False for loopback, private, link-local, unique local, carrier-grade NAT, benchmarking, multicast, unspecified
    /// and reserved addresses, also in their IPv6 forms that carry an IPv4 address.
    /// </summary>
    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            return IsPublic(address.MapToIPv4());

        byte[] bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] switch
            {
                0 or 10 or 127 => false,
                100 => bytes[1] is < 64 or > 127,
                169 => bytes[1] != 254,
                172 => bytes[1] is < 16 or > 31,
                192 => !(bytes[1] == 168 || (bytes[1] == 0 && bytes[2] == 0)),
                198 => bytes[1] is not (18 or 19),
                >= 224 => false,
                _ => true,
            };
        }

        // NAT64 (64:ff9b::/96) and 6to4 (2002::/16) lead to the IPv4 address inside them.
        if (bytes.AsSpan(0, 12).SequenceEqual<byte>([0, 0x64, 0xff, 0x9b, 0, 0, 0, 0, 0, 0, 0, 0]))
            return IsPublic(new IPAddress(bytes.AsSpan(12, 4)));
        if (bytes[0] == 0x20 && bytes[1] == 0x02)
            return IsPublic(new IPAddress(bytes.AsSpan(2, 4)));

        // Only global unicast (2000::/3): that leaves out ::, ::1, fc00::/7, fe80::/10, fec0::/10 and ff00::/8.
        return (bytes[0] & 0xe0) == 0x20;
    }
}
