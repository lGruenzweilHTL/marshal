using Marshal.Abstractions;

namespace Marshal.Plugins.Http;

/// <summary>
/// The HTTP requests of one tool call. An error of type <see cref="ErrorType.Unavailable"/> is a connection failure the
/// script may handle; every other error refuses the request and ends the call.
/// </summary>
public interface IPluginHttp
{
    /// <summary>Sends <paramref name="request"/> to one of the plugin's connections.</summary>
    Task<Result<PluginHttpResponse>> SendAsync(PluginHttpRequest request, CancellationToken cancellationToken);
}

/// <summary>A request as the script described it; nothing in it is checked yet.</summary>
/// <param name="Connection">Name of the connection.</param>
/// <param name="Method">HTTP method in upper case.</param>
/// <param name="Path">Path relative to the connection's URL.</param>
/// <param name="Query">Query parameters in order, not encoded.</param>
/// <param name="Body">Body text, or null.</param>
/// <param name="ContentType">Media type of the body, or null without a body.</param>
/// <param name="Accept">Value of the <c>Accept</c> header, or null.</param>
public sealed record PluginHttpRequest(
    string Connection,
    string Method,
    string Path,
    IReadOnlyList<KeyValuePair<string, string>> Query,
    string? Body = null,
    string? ContentType = null,
    string? Accept = null);

/// <summary>The server's answer, whatever its status.</summary>
/// <param name="Status">HTTP status code.</param>
/// <param name="ContentType">Media type without parameters, or null.</param>
/// <param name="Body">The whole body.</param>
public sealed record PluginHttpResponse(int Status, string? ContentType, byte[] Body);
