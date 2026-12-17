using System.Text.Json.Nodes;
using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// One kind of editable <c>/config</c> file (<c>risk.yaml</c>, <c>mcp/*.yaml</c>, ...): which paths belong to it, its naming
/// rules, a check of candidate text that reuses what the load accepts, and how a saved file is applied.
/// Paths are relative to the config directory, with <c>/</c> as separator. A path no kind matches is not editable.
/// </summary>
public interface IConfigFileKind
{
    /// <summary>Stable kind name: <c>marshal</c>, <c>risk</c>, <c>satellites</c>, <c>plugins</c>, <c>mcp</c>, <c>skill</c> or <c>template</c>.</summary>
    string Name { get; }

    /// <summary>
    /// True when a change to the file only applies after a restart (the file is not reloaded). Saving it still validates it,
    /// and <see cref="Reload"/> does nothing.
    /// </summary>
    bool RequiresRestart { get; }

    /// <summary>True when <paramref name="relativePath"/> is a file of this kind. Unsafe paths (<c>..</c>, hidden or empty segments) match no kind.</summary>
    bool Matches(string relativePath);

    /// <summary>The problem with the file name when a file is created at this path, or <c>null</c>. Existing files are not checked against it.</summary>
    ConfigValidationError? ValidateName(string relativePath);

    /// <summary>Every error of <paramref name="text"/> as the content of the file at <paramref name="relativePath"/>, without loading it.</summary>
    IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text);

    /// <summary>Applies the file as it is on disk (changed, created or deleted), as the watcher would. Fails with what the load rejected.</summary>
    Result Reload(string relativePath);

    /// <summary>
    /// JSON Schema of the file for the form view (see <see cref="ConfigSchema"/>); <c>null</c> when the file can only be edited
    /// as text. A new instance on every call. For Markdown files it describes the frontmatter.
    /// </summary>
    JsonNode? Schema(string relativePath) => null;

    /// <summary>
    /// The YAML the form edits: the whole text, or the frontmatter of a Markdown file (empty without one); <c>null</c> when
    /// the file has no <see cref="Schema"/>. Raw-only paths and patches refer to this YAML.
    /// </summary>
    string? FormYaml(string relativePath, string text) => null;
}
