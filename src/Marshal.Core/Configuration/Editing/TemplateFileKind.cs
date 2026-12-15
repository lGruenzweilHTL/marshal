using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Core.Templates;

namespace Marshal.Core.Configuration.Editing;

/// <summary><c>templates/&lt;name&gt;.md</c>, one template per file.</summary>
public sealed class TemplateFileKind(FileTemplateCatalog catalog, IConfigSecretScanner scanner) : IConfigFileKind
{
    private const string Directory = "templates";

    /// <inheritdoc />
    public string Name => "template";

    /// <inheritdoc />
    public bool RequiresRestart => false;

    /// <inheritdoc />
    public bool Matches(string relativePath) => FileName(relativePath) is not null;

    /// <inheritdoc />
    public ConfigValidationError? ValidateName(string relativePath) =>
        FileName(relativePath) is { } file && FileTemplateCatalog.IsValidName(file[..^".md".Length])
            ? null
            : new ConfigValidationError(null, null, null, "The template name must be lowercase letters, digits, hyphens and underscores, ending in .md.");

    /// <inheritdoc />
    public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text) =>
        FileTemplateCatalog.ValidateText(FileName(relativePath) ?? relativePath, text, scanner).Errors;

    /// <inheritdoc />
    public Result Reload(string relativePath)
    {
        catalog.Reload();
        string? file = FileName(relativePath);
        return ConfigReload.Of(catalog.Errors.Where(error => error.File == file));
    }

    /// <inheritdoc />
    public JsonNode? Schema(string relativePath) => ConfigSchema.Of(typeof(TemplateFrontmatter));

    /// <inheritdoc />
    public string? FormYaml(string relativePath, string text) => MarkdownFrontmatter.Split(text)?.Yaml ?? string.Empty;

    private static string? FileName(string relativePath)
    {
        string[]? segments = ConfigPaths.Segments(relativePath);
        return segments is [Directory, { Length: > 3 } file] && file.EndsWith(".md", StringComparison.Ordinal) ? file : null;
    }
}
