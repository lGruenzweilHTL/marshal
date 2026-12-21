using Marshal.Api.Cli.Setup;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Configuration.Migrations;

namespace Marshal.Api.Cli;

/// <summary>
/// Validates a config directory held in memory with the startup rules (<see cref="SetupValidator"/>): the files go to a
/// temporary directory that is deleted afterwards; <paramref name="secretsDirectory"/> is only read for the secret names.
/// </summary>
internal sealed class ConfigCandidateValidator(string secretsDirectory) : IConfigCandidateValidator
{
    public IReadOnlyList<ConfigValidationError> Validate(IReadOnlyDictionary<string, string> files)
    {
        string root = Directory.CreateTempSubdirectory("marshal-config-check-").FullName;
        try
        {
            string config = Path.Combine(root, "config");
            foreach ((string path, string text) in files)
            {
                string target = Path.Combine(config, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, text);
            }

            Directory.CreateDirectory(config);
            return [.. new SetupValidator().Validate(config, secretsDirectory)
                .Select(error => new ConfigValidationError(error.Key, null, null, $"{error.Message} ({error.Source})"))];
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
