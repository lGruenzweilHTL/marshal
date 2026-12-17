using Marshal.Abstractions;

namespace Marshal.Plugins.Scripting;

/// <summary>Errors Marshal itself reports for a plugin call. Their messages never contain text of a script.</summary>
internal static class PluginErrors
{
    public static Error Failed { get; } = new("plugin.failed", "The plugin's script failed. The log has the details.");

    public static Error Time { get; } = Limit("took too long");

    public static Error Busy { get; } = Limit("had to wait too long because other plugin calls are still running");

    public static Error OutputTooLarge(int bytes) =>
        new("plugin.output_too_large", $"The plugin's result is too large; the limit is {bytes / 1024} KB. Ask for less data.");

    public static Error Limit(string what) => new("plugin.limit", $"The plugin call was stopped because it {what}.");
}
