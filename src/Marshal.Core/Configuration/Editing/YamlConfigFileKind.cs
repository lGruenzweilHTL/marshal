using System.Text.Json.Nodes;
using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>A single hot-reloaded YAML file of the config directory.</summary>
public abstract class YamlConfigFileKind<T>(string name, string path, YamlConfigFile<T> file) : IConfigFileKind
    where T : class, new()
{
    /// <inheritdoc />
    public string Name { get; } = name;

    /// <inheritdoc />
    public bool RequiresRestart => false;

    /// <inheritdoc />
    public bool Matches(string relativePath) => relativePath == path;

    /// <inheritdoc />
    public ConfigValidationError? ValidateName(string relativePath) => null;

    /// <inheritdoc />
    public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text) => file.ValidateText(text).Errors;

    /// <inheritdoc />
    public Result Reload(string relativePath) => file.Reload();

    /// <inheritdoc />
    public JsonNode? Schema(string relativePath) => ConfigSchema.Of(typeof(T));

    /// <inheritdoc />
    public string? FormYaml(string relativePath, string text) => text;
}
