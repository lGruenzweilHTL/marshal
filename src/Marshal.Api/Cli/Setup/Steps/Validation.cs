using System.Text.RegularExpressions;
using Marshal.Api.Hosting;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>The checks the questions share.</summary>
internal static partial class Validation
{
    public static string? Url(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host)
            ? null
            : "Enter a URL that starts with http:// or https://.";

    public static string? ModelName(string value) =>
        ModelNamePattern().IsMatch(value) ? null : "A model name has no spaces, for example qwen3:8b.";

    public static string? Domain(string value) =>
        DomainPattern().IsMatch(value) ? null : "Enter a host name without http:// or a path, for example marshal.example.com.";

    public static string? Proxies(string value)
    {
        foreach (string entry in SplitList(value))
        {
            if (!HttpOptionsValidator.TryParse(entry, out _, out _))
                return $"{entry} is not an IP address or a CIDR network such as 10.0.0.0/8.";
        }

        return null;
    }

    /// <summary>Splits a comma separated answer into trimmed, non-empty entries.</summary>
    public static IReadOnlyList<string> SplitList(string value) =>
        value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._:/@+-]*$")]
    private static partial Regex ModelNamePattern();

    [GeneratedRegex(@"^(?=.{1,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,}$|^localhost$")]
    private static partial Regex DomainPattern();
}
