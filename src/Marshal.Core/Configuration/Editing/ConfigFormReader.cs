using System.Text.Json.Nodes;
using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>Builds the <see cref="ConfigForm"/> of a file from its kind and text.</summary>
public sealed class ConfigFormReader(IYamlPatcher patcher)
{
    /// <summary>The form of the file, or <c>null</c> when its kind has no schema for the path (raw editor only).</summary>
    public ConfigForm? Read(IConfigFileKind kind, string relativePath, string text)
    {
        if (kind.Schema(relativePath) is not { } schema)
            return null;

        string yaml = kind.FormYaml(relativePath, text) ?? string.Empty;
        Result<JsonNode?> values = YamlJson.Parse(yaml);
        if (values.IsFailure)
            return new ConfigForm(schema, null, []);

        Result<IReadOnlyList<string>> rawOnly = patcher.FindRawOnlyPaths(yaml);
        return new ConfigForm(schema, values.Value ?? new JsonObject(), rawOnly.IsSuccess ? rawOnly.Value : []);
    }
}
