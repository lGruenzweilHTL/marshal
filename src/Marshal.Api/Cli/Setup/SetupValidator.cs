using System.Collections;
using Marshal.Abstractions.Configuration;
using Marshal.Api.Configuration;
using Marshal.Api.Hosting;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Checks a written setup with the rules Marshal applies at startup: it builds the host's services over the folder's
/// <c>config/</c> (as <c>/config</c>) and <c>secrets/</c> and runs <see cref="ConfigurationStage.Check"/>. Needs neither a
/// database nor a secret value, and starts nothing.
/// </summary>
internal sealed class SetupValidator
{
    public IReadOnlyList<StartupError> Validate(string folder) => Validate(Path.Combine(folder, "config"), Path.Combine(folder, "secrets"));

    /// <summary>The same check for a config directory and a secrets directory that do not share a parent.</summary>
    public IReadOnlyList<StartupError> Validate(string configDirectory, string secretsDirectory)
    {
        var environment = new Hashtable
        {
            [MarshalApp.ConfigDirectoryVariable] = configDirectory,
            ["MARSHAL__Paths__Secrets"] = secretsDirectory,
            ["MARSHAL__Paths__Data"] = Path.Combine(Path.GetTempPath(), "marshal-init-data"),
            // Building the services logs warnings meant for a running instance (Data Protection keys not persisted).
            ["MARSHAL__Logging__LogLevel__Default"] = "None",
        };

        try
        {
            using WebApplication app = MarshalApp.Create([], environment);
            return ConfigurationStage.Check(app.Services, environment);
        }
        catch (StartupFailedException failure)
        {
            return failure.Errors;
        }
        catch (OptionsValidationException failure)
        {
            // Some checks read an options value that is invalid while the options stage has not reported it (ha.url without
            // ha.tokenSecret); the failure names the key like the stage does.
            return [.. failure.Failures.Select(message => ConfigurationErrors.Locate(message, environment))];
        }
    }
}
