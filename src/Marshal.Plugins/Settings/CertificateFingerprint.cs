using System.Text.RegularExpressions;

namespace Marshal.Plugins.Settings;

/// <summary>SHA-256 fingerprints of certificates as users write them.</summary>
internal static partial class CertificateFingerprint
{
    /// <summary>64 uppercase hex digits, or null when <paramref name="value"/> is not a fingerprint.</summary>
    public static string? Normalize(string? value) =>
        value?.Replace(":", "", StringComparison.Ordinal).Trim().ToUpperInvariant() is { } hex && Sha256Pattern().IsMatch(hex) ? hex : null;

    [GeneratedRegex("^[0-9A-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Pattern();
}
