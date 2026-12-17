using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Plugins.Catalog;

namespace Marshal.Plugins.Settings;

/// <summary>
/// <c>plugins.yaml</c>, also checked against the manifests of the plugins that are there. A missing value is no error: the
/// plugin just stays inactive until it is set.
/// </summary>
public sealed class PluginsFileKind(YamlConfigFile<PluginsFile> file, IPluginCatalog catalog) : IConfigFileKind
{
    /// <inheritdoc />
    public string Name => "plugins";

    /// <inheritdoc />
    public bool RequiresRestart => false;

    /// <inheritdoc />
    public bool Matches(string relativePath) => relativePath == PluginsFile.FileName;

    /// <inheritdoc />
    public ConfigValidationError? ValidateName(string relativePath) => null;

    /// <inheritdoc />
    public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text)
    {
        ConfigTextValidation<PluginsFile> validation = file.ValidateText(text);
        if (!validation.IsValid)
            return validation.Errors;

        PluginsFile candidate = validation.Value!;
        return
        [
            .. catalog.Plugins
                .Where(plugin => !plugin.Bundle.IsBundled && plugin.Checked.Manifest is not null && candidate.ValuesOf(plugin.Id) is not null)
                .SelectMany(plugin => PluginConfiguration.Resolve(plugin.Checked.Manifest!, candidate.ValuesOf(plugin.Id)).Problems)
                .Select(problem => ConfigErrors.At(problem.Path, problem.Message, text)),
        ];
    }

    /// <inheritdoc />
    public Result Reload(string relativePath) => file.Reload();

    /// <inheritdoc />
    public JsonNode? Schema(string relativePath) => ConfigSchema.Of(typeof(PluginsFile));

    /// <inheritdoc />
    public string? FormYaml(string relativePath, string text) => text;
}
