using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>The rules of Marshal's integrations for an answer, checked while asking so that a wrong answer does not fail the validation at the end.</summary>
internal static partial class ServiceInput
{
    private static readonly string[] _localSuffixes = [".lan", ".local", ".home.arpa", ".internal", ".localdomain"];

    /// <summary>An https address, or http for a host on the local network (CalDAV sends a password).</summary>
    public static string? HttpsOrLocalHttp(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? url) || url.Scheme is not ("http" or "https"))
            return "Enter an address that starts with https:// (http:// only for a host on your network).";

        return url.Scheme == Uri.UriSchemeHttps || IsLocal(url.Host) ? null : "A password must not cross the internet in clear text: use https://.";
    }

    public static string? Https(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? url) && url.Scheme == Uri.UriSchemeHttps ? null : "Enter an address that starts with https://.";

    /// <summary>A fingerprint: 64 hex digits, colons allowed. Empty is fine (the question is optional).</summary>
    public static string? Fingerprint(string value) =>
        value.Length == 0 || Normalize(value) is not null ? null : "A SHA-256 fingerprint has 64 hex digits, colons allowed (AB:CD:...).";

    public static string? Normalize(string value) =>
        value.Replace(":", "", StringComparison.Ordinal).Trim().ToUpperInvariant() is { } hex && HexDigits64().IsMatch(hex) ? hex : null;

    /// <summary>
    /// <c>AB:CD:...</c>, the form the example config shows. The config's secret scan rejects 32 or more hex digits in a row as a
    /// credential, so a fingerprint is never written without the colons.
    /// </summary>
    public static string? WithColons(string value) =>
        Normalize(value) is { } hex ? string.Join(':', Enumerable.Range(0, 32).Select(index => hex.Substring(index * 2, 2))) : null;

    /// <summary>Remembers that the answers use the secret <paramref name="name"/> (when the install has it).</summary>
    public static void UseSecret(SetupDraft draft, ServiceAnswers answers, string name)
    {
        if (name.Length > 0 && draft.Secrets.ContainsKey(name))
            answers.SecretNames.Add(name);
    }

    /// <summary>The ids of the others (the answers to <paramref name="key"/>) do not contain <paramref name="value"/>.</summary>
    public static string? Unique(string value, IReadOnlyList<ServiceAnswers> others, string key, string what) =>
        others.Any(other => other.Get(key) == value) ? $"You already added a {what} named {value}." : null;

    private static bool IsLocal(string host)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out IPAddress? address))
        {
            if (IPAddress.IsLoopback(address))
                return true;
            if (address.AddressFamily == AddressFamily.InterNetworkV6)
                return address.IsIPv6UniqueLocal || address.IsIPv6LinkLocal;

            byte[] bytes = address.GetAddressBytes();
            return bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 || bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 169 && bytes[1] == 254;
        }

        return !host.Contains('.', StringComparison.Ordinal) || _localSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex("^[0-9A-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexDigits64();
}
