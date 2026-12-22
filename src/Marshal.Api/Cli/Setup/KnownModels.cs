namespace Marshal.Api.Cli.Setup;

/// <summary>
/// What the installer knows about models by name: Claude models take images and have a price (Anthropic's price page, US dollars
/// per million tokens at standard rates), and the download size of the Ollama models it suggests. A model that is not listed
/// gets nothing written: its settings stay out of the config.
/// </summary>
internal static class KnownModels
{
    private sealed record Claude(string Id, double Input, double Output, double Cached);

    private static readonly Claude[] _claude =
    [
        new("claude-haiku-5-5", 0.10, 0.50, 0.01),
        new("claude-sonnet-5-5", 2, 10, 0.10),
        new("claude-opus-5-5", 4, 20, 0.20),
        new("claude-fable-5-2", 8, 40, 0.20),
    ];

    private static readonly Dictionary<string, double> _downloadGb = new(StringComparer.OrdinalIgnoreCase)
    {
        ["qwen3:8b"] = 5.2,
        ["qwen3:30b"] = 19,
        ["bge-m3"] = 1.2,
    };

    /// <summary>The price of a known Claude model (an id with a date suffix counts); null for any other model.</summary>
    public static (double Input, double Output, double Cached)? ClaudePrice(string model)
    {
        Claude? known = _claude.FirstOrDefault(claude => model == claude.Id || model.StartsWith(claude.Id + "-", StringComparison.Ordinal));
        return known is null ? null : (known.Input, known.Output, known.Cached);
    }

    /// <summary>The download size in GB of an Ollama model the installer suggests; null when it does not know it.</summary>
    public static double? DownloadGb(string model) => _downloadGb.TryGetValue(model, out double size) ? size : null;
}
