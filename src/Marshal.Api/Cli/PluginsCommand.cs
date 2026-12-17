using Marshal.Core.Configuration;
using Marshal.Plugins.Bundled;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Scripting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Marshal.Api.Cli;

/// <summary>
/// <c>marshal plugins validate &lt;dir&gt;</c>: checks a plugin folder like loading does, for plugin authors. Needs no
/// configuration, database or network and runs none of the plugin's code.
/// </summary>
internal sealed class PluginsCommand(TextWriter output, TextWriter error)
{
    private const string Usage = """
        Usage:
          marshal plugins validate <dir>
        """;

    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        if (args is not ["validate", { Length: > 0 } argument])
        {
            await error.WriteLineAsync(Usage);
            return 2;
        }

        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(argument));
        if (!Directory.Exists(directory))
        {
            await error.WriteLineAsync($"The folder {directory} does not exist.");
            return 1;
        }

        var scanner = new ConfigSecretScanner();
        using var scripts = new JintScriptHost(PluginLimits.Default, TimeProvider.System, NullLogger<JintScriptHost>.Instance);
        var plugin = CheckedPlugin.Of(PluginBundleReader.ReadDirectory(directory, isBundled: false, scanner), BundledPlugins.ConfiguredIn.Keys.ToHashSet(), scripts, scanner);
        ct.ThrowIfCancellationRequested();
        if (plugin.Manifest is not { } manifest || plugin.Problems.Count > 0)
        {
            foreach (PluginProblem problem in plugin.Problems)
                await error.WriteLineAsync(Printable(problem.ToString()));
            return 1;
        }

        await output.WriteLineAsync(Printable($"{manifest.Id} {manifest.Version} is valid."));
        await output.WriteLineAsync();
        await SectionAsync("Tools", manifest.Tools.Select(tool => ($"{manifest.Namespace}.{tool.Name}", Describe(tool))));
        await SectionAsync("Connections", manifest.Connections.Select(connection => (connection.Name, Describe(connection))));
        await SectionAsync("Settings", manifest.Settings.Select(setting => (setting.Key, setting.Default is { } value ? $"default {value}" : "required")));
        await SectionAsync("Skills", plugin.Skills.Select(skill => (skill.Name, skill.Description)));
        return 0;
    }

    private async Task SectionAsync(string title, IEnumerable<(string Name, string Text)> entries)
    {
        (string Name, string Text)[] all = [.. entries];
        if (all.Length == 0)
            return;

        int width = all.Max(entry => entry.Name.Length);
        await output.WriteLineAsync($"{title}:");
        foreach ((string name, string text) in all)
            await output.WriteLineAsync(Printable($"  {name.PadRight(width)}  {text}"));
    }

    private static string Describe(PluginToolManifest tool) =>
        $"{tool.Tier.ToString().ToLowerInvariant()}, {(tool.TrustedOutput ? "trusted" : "untrusted")} output, {string.Join(' ', tool.Methods)}{(tool.Persists ? ", persists" : "")}";

    private static string Describe(PluginConnection connection)
    {
        string auth = connection.Auth.Type switch
        {
            PluginAuthType.Header => $"header {connection.Auth.Name}",
            PluginAuthType.Query => $"query parameter {connection.Auth.Name}",
            PluginAuthType.Basic => "basic authentication",
            _ => "no authentication",
        };
        return $"{connection.Url?.ToString() ?? "URL set by the user"}, {auth}";
    }

    // Texts of the plugin must not control the terminal.
    private static string Printable(string text) => string.Concat(text.Select(character => char.IsControl(character) ? ' ' : character));
}
