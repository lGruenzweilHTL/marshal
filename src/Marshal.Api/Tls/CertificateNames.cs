using System.Net;
using System.Text.RegularExpressions;

namespace Marshal.Api.Tls;

/// <summary>A configured name: a DNS name (lower case) or an IP address in its canonical text form.</summary>
internal readonly partial record struct CertificateName(string Text, IPAddress? Address)
{
    public bool IsAddress => Address is not null;

    public static bool TryParse(string? entry, out CertificateName name)
    {
        name = default;
        string text = entry?.Trim() ?? "";
        if (IPAddress.TryParse(text, out IPAddress? address) && !text.Contains('%', StringComparison.Ordinal))
        {
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();
            name = new CertificateName(address.ToString(), address);
            return true;
        }

        if (text.Length is 0 or > 253 || !HostName().IsMatch(text))
            return false;
        name = new CertificateName(text.ToLowerInvariant(), null);
        return true;
    }

    /// <summary>Parses and de-duplicates; entries that do not parse are dropped (the options validator reports them).</summary>
    public static List<CertificateName> ParseAll(IEnumerable<string> entries) =>
        [.. entries
            .Select(entry => TryParse(entry, out CertificateName name) ? (CertificateName?)name : null)
            .OfType<CertificateName>()
            .DistinctBy(name => name.Text)
            .OrderBy(name => name.Text, StringComparer.Ordinal)];

    [GeneratedRegex(@"^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$", RegexOptions.CultureInvariant)]
    private static partial Regex HostName();
}
