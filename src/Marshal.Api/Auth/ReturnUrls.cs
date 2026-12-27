namespace Marshal.Api.Auth;

/// <summary>
/// Post-login redirect targets. Only app-relative paths are accepted, so login cannot become an open redirect.
/// </summary>
internal static class ReturnUrls
{
    public const string Default = "/";

    public static bool IsLocal(string url) =>
        // Browsers drop tabs and line breaks and read a backslash as a slash, so either could turn a path into another host.
        url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal) && !url.Contains('\\') && !url.Any(char.IsControl);
}
