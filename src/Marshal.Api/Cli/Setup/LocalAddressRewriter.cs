using System.Net;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Turns an address that points to the machine itself into the one the Marshal container uses to reach the host: inside a
/// container <c>localhost</c> is the container. The one place that does this, for every URL question of the wizard (Home
/// Assistant, model servers, services). The setup container resolves <c>host.docker.internal</c> too, so the tests of an answer
/// use the same address as the running instance.
/// </summary>
internal static class LocalAddressRewriter
{
    /// <summary>The name of the host as seen from a container; <c>compose.yaml</c> maps it with <c>host-gateway</c> on Linux.</summary>
    public const string HostName = "host.docker.internal";

    /// <param name="Url">The address to use.</param>
    /// <param name="Changed">True when <see cref="Url"/> differs from the input because it pointed to this machine.</param>
    public readonly record struct Result(string Url, bool Changed);

    public static Result Rewrite(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || !IsLoopback(uri.Host))
            return new Result(url, false);

        return new Result(new UriBuilder(uri) { Host = HostName }.Uri.ToString(), true);
    }

    private static bool IsLoopback(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        return IPAddress.TryParse(host.Trim('[', ']'), out IPAddress? address) && IPAddress.IsLoopback(address);
    }
}
