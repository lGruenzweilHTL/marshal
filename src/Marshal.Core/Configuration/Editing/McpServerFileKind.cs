using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Abstractions.Mcp;
using Marshal.Core.Mcp;

namespace Marshal.Core.Configuration.Editing;

/// <summary><c>mcp/&lt;name&gt;.yaml</c>, one server per file.</summary>
public sealed class McpServerFileKind(YamlMcpServerCatalog catalog, IConfigSecretScanner scanner) : IConfigFileKind
{
    private const string Directory = "mcp";

    /// <inheritdoc />
    public string Name => "mcp";

    /// <inheritdoc />
    public bool RequiresRestart => false;

    /// <inheritdoc />
    public bool Matches(string relativePath) => FileName(relativePath) is not null;

    /// <inheritdoc />
    public ConfigValidationError? ValidateName(string relativePath) =>
        FileName(relativePath) is { } file && ConfigNames.IsSimple(file[..^".yaml".Length])
            ? null
            : new ConfigValidationError(null, null, null, "The file name must be lowercase letters, digits, hyphens and underscores, ending in .yaml.");

    /// <inheritdoc />
    public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text)
    {
        string file = FileName(relativePath) ?? relativePath;
        ConfigTextValidation<McpServerDefinition> validation = YamlMcpServerCatalog.ValidateText(file, text, scanner);
        if (!validation.IsValid)
            return validation.Errors;

        // Rejected on load as well: an id or namespace another file already uses.
        McpServerDefinition server = validation.Value!;
        foreach (McpServerDefinition other in catalog.Servers.Where(other => other.File != file))
        {
            if (other.Id == server.Id)
                return [ConfigErrors.At("id", $"Server id '{server.Id}' is already configured in {other.File}.", text)];
            if (other.Namespace == server.Namespace)
                return [ConfigErrors.At(text.Contains("toolPrefix", StringComparison.Ordinal) ? "toolPrefix" : "id", $"Namespace '{server.Namespace}' is already used by {other.File}.", text)];
        }

        return [];
    }

    /// <inheritdoc />
    public Result Reload(string relativePath)
    {
        catalog.Reload();
        string? file = FileName(relativePath);
        return ConfigReload.Of(catalog.Errors.Where(error => error.File == file));
    }

    /// <inheritdoc />
    public JsonNode? Schema(string relativePath) => ConfigSchema.Of(typeof(McpServerFile));

    /// <inheritdoc />
    public string? FormYaml(string relativePath, string text) => text;

    private static string? FileName(string relativePath)
    {
        string[]? segments = ConfigPaths.Segments(relativePath);
        return segments is [Directory, { Length: > 5 } file] && file.EndsWith(".yaml", StringComparison.Ordinal) ? file : null;
    }
}
