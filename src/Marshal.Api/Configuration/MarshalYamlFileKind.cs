using System.Collections;
using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Abstractions.Configuration;
using Marshal.Api.Hosting;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Configuration;

/// <summary>
/// <c>marshal.yaml</c>. A change applies after a restart: the file is added to <see cref="IConfiguration"/> without reloading.
/// The check builds the configuration the candidate text would give (defaults, the text, then the environment variables) and
/// runs the startup configuration stage over it, so the editor reports what the next start would reject.
/// </summary>
public sealed class MarshalYamlFileKind(IConfigSecretScanner scanner, IDictionary environment) : IConfigFileKind
{
    /// <inheritdoc />
    public string Name => "marshal";

    /// <inheritdoc />
    public bool RequiresRestart => true;

    /// <inheritdoc />
    public bool Matches(string relativePath) => relativePath == MarshalConfiguration.MainFile;

    /// <inheritdoc />
    public ConfigValidationError? ValidateName(string relativePath) => null;

    /// <inheritdoc />
    public IReadOnlyList<ConfigValidationError> Validate(string relativePath, string text)
    {
        // Position only: the parser message can quote the content.
        if (YamlKeyLocator.SyntaxError(text) is { } syntax)
            return [syntax];

        Result<IReadOnlyList<ConfigSecretFinding>> scan = scanner.Scan(MarshalConfiguration.MainFile, text);
        if (scan.IsFailure)
            return [new ConfigValidationError(null, null, null, "is not valid YAML.")];

        List<ConfigValidationError> errors = [.. scan.Value.Select(finding => ConfigErrors.FromFinding(finding, text))];
        foreach (StartupError error in ConfigurationStage.CheckConfiguration(MarshalConfiguration.FromText(text, environment), environment))
        {
            // A key with a literal secret is reported by the scan and again as a secret set in configuration.
            if (error.Key is null || !scan.Value.Any(finding => finding.KeyPath == error.Key))
                errors.Add(FromStartupError(error, text));
        }

        return errors;
    }

    /// <inheritdoc />
    /// <remarks>The file is not reloaded; a saved change is picked up by the next start.</remarks>
    public Result Reload(string relativePath) => Result.Success();

    /// <inheritdoc />
    public JsonNode? Schema(string relativePath) => relativePath == MarshalConfiguration.MainFile ? MarshalYamlSchema.Create() : null;

    /// <inheritdoc />
    public string? FormYaml(string relativePath, string text) => relativePath == MarshalConfiguration.MainFile ? text : null;

    // A key set by an environment variable is not in the text: the error names the variable instead of a line.
    private static ConfigValidationError FromStartupError(StartupError error, string text)
    {
        if (error.Source != MarshalConfiguration.MainFile)
            return new ConfigValidationError(error.Key, null, null, $"{error.Message} (set by the environment variable {error.Source})");

        return ConfigErrors.At(error.Key, error.Message, text);
    }
}
