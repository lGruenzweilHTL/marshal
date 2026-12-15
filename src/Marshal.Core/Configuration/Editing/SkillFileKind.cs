using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Core.Skills;

namespace Marshal.Core.Configuration.Editing;

/// <summary><c>skills/&lt;name&gt;/SKILL.md</c> and the other text files in the skill folder.</summary>
public sealed class SkillFileKind(FileSkillCatalog catalog, IConfigSecretScanner scanner) : IConfigFileKind
{
    private const string Directory = "skills";

    /// <inheritdoc />
    public string Name => "skill";

    /// <inheritdoc />
    public bool RequiresRestart => false;

    /// <inheritdoc />
    public bool Matches(string relativePath) => Parse(relativePath) is not null;

    /// <inheritdoc />
    public ConfigValidationError? ValidateName(string relativePath) =>
        Parse(relativePath) is { } parsed && FileSkillCatalog.IsValidName(parsed.Skill)
            ? null
            : new ConfigValidationError(null, null, null, "The skill name must be 1-64 lowercase letters, digits and single hyphens, not starting or ending with a hyphen.");

    /// <inheritdoc />
    public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text)
    {
        if (Parse(relativePath) is not { } parsed)
            return [new ConfigValidationError(null, null, null, "is not a skill file.")];

        if (parsed.File == FileSkillCatalog.SkillFile)
            return FileSkillCatalog.ValidateText(parsed.Skill, text, scanner).Errors;

        return ValidateOtherFile(parsed.File, text);
    }

    /// <inheritdoc />
    public Result Reload(string relativePath)
    {
        catalog.Reload();
        string? skill = Parse(relativePath)?.Skill;
        return ConfigReload.Of(catalog.Errors.Where(error => error.File.StartsWith($"{skill}/", StringComparison.Ordinal)));
    }

    /// <inheritdoc />
    public JsonNode? Schema(string relativePath) => IsSkillFile(relativePath) ? ConfigSchema.Of(typeof(SkillFrontmatter)) : null;

    /// <inheritdoc />
    public string? FormYaml(string relativePath, string text) => IsSkillFile(relativePath) ? MarkdownFrontmatter.Split(text)?.Yaml ?? string.Empty : null;

    private static bool IsSkillFile(string relativePath) => Parse(relativePath) is { } parsed && parsed.File == FileSkillCatalog.SkillFile;

    // The same checks the catalog applies to the other files of a skill: size, text only, literal secrets.
    private List<ConfigValidationError> ValidateOtherFile(string file, string text)
    {
        var errors = new List<ConfigValidationError>();
        if (System.Text.Encoding.UTF8.GetByteCount(text) > FileSkillCatalog.MaxFileBytes)
            errors.Add(new ConfigValidationError(null, null, null, $"is larger than {FileSkillCatalog.MaxFileBytes / 1024} KiB and would not be loaded."));
        if (text.Contains('\0', StringComparison.Ordinal))
            errors.Add(new ConfigValidationError(null, null, null, "must be a text file."));

        if (file.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
        {
            Result<IReadOnlyList<ConfigSecretFinding>> scan = scanner.Scan(file, text);
            if (scan.IsSuccess)
                errors.AddRange(scan.Value.Select(finding => ConfigErrors.FromFinding(finding, text)));
        }

        errors.AddRange(scanner.ScanText(file, text).Select(finding => ConfigErrors.FromTextFinding(finding, 0)));
        return errors;
    }

    private static (string Skill, string File)? Parse(string relativePath)
    {
        string[]? segments = ConfigPaths.Segments(relativePath);
        return segments is [Directory, { } skill, .. { Length: > 0 } rest] ? (skill, string.Join('/', rest)) : null;
    }
}
