using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Http;

namespace Marshal.Plugins.Scripting;

/// <summary>
/// Checks plugin scripts and runs their functions in a sandbox.
/// </summary>
public interface IPluginScriptHost
{
    /// <summary>Checks syntax, forbidden language features and that every tool has its function. Runs nothing.</summary>
    /// <param name="source">Text of <c>plugin.js</c>.</param>
    /// <param name="tools">Names of the tools in the manifest.</param>
    PluginScriptParse Parse(string source, IReadOnlyCollection<string> tools);

    /// <summary>
    /// Runs one tool in a fresh script state and returns its result as text or JSON. Failures of the script are errors;
    /// only a cancelled <paramref name="cancellationToken"/> throws.
    /// </summary>
    Task<Result<string>> RunAsync(PluginScript script, PluginScriptCall call, CancellationToken cancellationToken);
}

/// <summary>Outcome of <see cref="IPluginScriptHost.Parse"/>.</summary>
/// <param name="Script">The script, or null when there are problems.</param>
/// <param name="Problems">Why it was rejected.</param>
public sealed record PluginScriptParse(PluginScript? Script, IReadOnlyList<PluginProblem> Problems);

/// <summary>One call of a tool.</summary>
/// <param name="PluginId">The plugin, for the log.</param>
/// <param name="Namespace">Prefix of the error codes.</param>
/// <param name="Tool">The tool's approved manifest entry.</param>
/// <param name="Arguments">Arguments of the model.</param>
/// <param name="Settings">The plugin's settings.</param>
/// <param name="Language">Language of the reply, for example <c>de</c>.</param>
/// <param name="TimeZone">IANA time zone of the user.</param>
/// <param name="Http">Sends the requests of this call.</param>
public sealed record PluginScriptCall(
    string PluginId,
    string Namespace,
    PluginToolManifest Tool,
    JsonElement Arguments,
    IReadOnlyDictionary<string, JsonElement> Settings,
    string Language,
    string TimeZone,
    IPluginHttp Http);
