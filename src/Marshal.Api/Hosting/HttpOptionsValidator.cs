using System.Net;
using Marshal.Api.Tls;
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

        ValidateLocalCertificate(options, errors);
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static void ValidateLocalCertificate(HttpOptions options, List<string> errors)
    {
        LocalCertificateOptions local = options.LocalCertificate;
        if (!local.Enabled)
            return;
        if (local.Names.Count == 0)
            errors.Add("http.localCertificate.names needs at least one DNS name or IP address while http.localCertificate.enabled is true.");
        for (int index = 0; index < local.Names.Count; index++)
        {
            string path = $"http.localCertificate.names[{index}]";
            if (!CertificateName.TryParse(local.Names[index], out _))
                errors.Add($"{path} must be a DNS name or an IP address (no wildcards, schemes or ports).");
        }

        if (local.Port is < 1 or > 65535)
            errors.Add("http.localCertificate.port must be between 1 and 65535.");
        else if (PlainHttpPorts(options.Urls).Contains(local.Port))
            errors.Add("http.localCertificate.port must differ from the port in http.urls.");
    }

    private static IEnumerable<int> PlainHttpPorts(string urls) =>
        urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(url => url.Replace("*", "0.0.0.0", StringComparison.Ordinal).Replace("+", "0.0.0.0", StringComparison.Ordinal))
            .Select(url => Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Port : -1);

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
