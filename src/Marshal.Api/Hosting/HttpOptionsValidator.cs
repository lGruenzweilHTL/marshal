using System.Net;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Hosting;

/// <summary>
/// Validates <c>http</c>; messages name the offending key.
/// </summary>
internal sealed class HttpOptionsValidator : IValidateOptions<HttpOptions>
{
    public ValidateOptionsResult Validate(string? name, HttpOptions options)
    {
        var errors = new List<string>();
        // UsePathBase throws on a value without the leading slash, and a trailing slash never matches a request path.
        if (!string.IsNullOrWhiteSpace(options.PathBase) && (!options.PathBase.StartsWith('/') || options.PathBase.EndsWith('/')))
            errors.Add("http.pathBase must start with '/' and not end with '/'.");
        if (string.IsNullOrWhiteSpace(options.Urls))
            errors.Add("http.urls is required.");
        for (int index = 0; index < options.TrustedProxies.Count; index++)
        {
            string path = $"http.trustedProxies[{index}]";
            if (!TryParse(options.TrustedProxies[index], out _, out _))
                errors.Add($"{path} must be an IP address or a CIDR network such as 10.0.0.0/8.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    /// <summary>A <c>/</c> entry is a network, anything else a single address.</summary>
    public static bool TryParse(string? entry, out System.Net.IPNetwork network, out IPAddress? address)
    {
        network = default;
        address = null;
        string text = entry?.Trim() ?? "";
        return text.Contains('/', StringComparison.Ordinal)
            ? System.Net.IPNetwork.TryParse(text, out network)
            : IPAddress.TryParse(text, out address);
    }
}
