namespace Marshal.Plugins.Bundles;

/// <summary>Rules for the base URL of a connection.</summary>
internal static class PluginUrl
{
    /// <summary>Parses an absolute http(s) URL without credentials, query or fragment; returns the problem or null.</summary>
    public static string? TryParse(string? text, out Uri? url)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out url) || url.Scheme is not ("http" or "https") || url.Host.Length == 0)
        {
            url = null;
            return "must be an absolute http or https URL.";
        }

        if (url.UserInfo.Length > 0)
            return "must not contain a user name or password.";

        return url.Query.Length > 0 || url.Fragment.Length > 0 ? "must not have a query or fragment." : null;
    }
}
