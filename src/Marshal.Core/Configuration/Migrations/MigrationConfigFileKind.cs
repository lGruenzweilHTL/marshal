using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Configuration.Migrations;

/// <summary>Every text file of the config directory (YAML, Markdown, JSON), so migrations can reach all of them through <see cref="IConfigFileStore"/>.</summary>
public sealed class MigrationConfigFileKind : IConfigFileKind
{
    private static readonly string[] _extensions = [".yaml", ".yml", ".md", ".json"];

    /// <inheritdoc />
    public string Name => "migration";

    /// <inheritdoc />
    public bool RequiresRestart => true;

    /// <inheritdoc />
    public bool Matches(string relativePath) =>
        ConfigPaths.Segments(relativePath) is not null && _extensions.Any(extension => relativePath.EndsWith(extension, StringComparison.Ordinal));

    /// <inheritdoc />
    public ConfigValidationError? ValidateName(string relativePath) => null;

    /// <inheritdoc />
    public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text) => [];

    /// <inheritdoc />
    public Result Reload(string relativePath) => Result.Success();
}
