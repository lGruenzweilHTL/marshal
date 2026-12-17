namespace Marshal.Plugins.Http;

/// <summary>Builds the address of a request and refuses every path that could leave the connection.</summary>
internal static class PluginRequestUri
{
    // A path that is still encoded after this many rounds is refused as well.
    private const int MaxDecodingRounds = 4;

    /// <summary>The full address without the script's query parameters, or null when the path is refused.</summary>
    /// <param name="baseUrl">URL of the connection, ending with a slash.</param>
    /// <param name="path">Path of the script, optionally with a query.</param>
    public static Uri? Create(Uri baseUrl, string path)
    {
        if (path.Any(character => char.IsControl(character) || character is '\\' or '#') || HasDotSegment(path.Split('?', 2)[0]))
        {
            return null;
        }

        return Uri.TryCreate(baseUrl, path, out Uri? uri)
            && uri.Scheme == baseUrl.Scheme
            && uri.Host == baseUrl.Host
            && uri.Port == baseUrl.Port
            && uri.UserInfo.Length == 0
            && uri.AbsolutePath.StartsWith(baseUrl.AbsolutePath, StringComparison.Ordinal)
                ? uri
                : null;
    }

    // Servers decode a path once or more before they resolve it, so every decoded form must be free of dot segments.
    private static bool HasDotSegment(string path)
    {
        for (int round = 0; round < MaxDecodingRounds; round++)
        {
            if (path.Split('/', '\\').Any(segment => segment is "." or ".."))
            {
                return true;
            }

            string decoded = Uri.UnescapeDataString(path);
            if (decoded == path)
            {
                return false;
            }

            path = decoded;
        }

        return true;
    }
}
