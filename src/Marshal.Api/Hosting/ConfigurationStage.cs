using System.Collections;
using System.Text.RegularExpressions;
using Marshal.Abstractions;
using Marshal.Abstractions.Configuration;
using Marshal.Abstractions.Mcp;
using Marshal.Abstractions.Skills;
using Marshal.Abstractions.Templates;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration;
using Marshal.Core.Guard;
using Marshal.Core.Satellites;
using Marshal.Core.Secrets;
using Marshal.Plugins.Settings;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Hosting;

/// <summary>
/// First startup stage: every check that needs neither the database nor a resolved secret. Runs after the app is
/// built and before the host starts (hosted services read options values while they are constructed), and collects
/// every error instead of stopping at the first one. The OpenAPI export builds the app without starting it and skips it.
/// </summary>
internal static partial class ConfigurationStage
{
    /// <summary>Throws <see cref="StartupFailedException"/> listing every configuration error.</summary>
    public static void Ensure(WebApplication app, IDictionary environment)
    {
        IReadOnlyList<StartupError> errors = Check(app.Services, environment);
        if (errors.Count > 0)
            throw new StartupFailedException(errors, StartupReport.IsVerbose(app.Configuration));
    }

    public static IReadOnlyList<StartupError> Check(IServiceProvider services, IDictionary environment)
    {
        List<StartupError> errors = [.. CheckConfiguration(services, environment)];
        bool optionsInvalid = errors.Count > 0;
        errors.AddRange(MainFileSecrets(services));
        errors.AddRange(ConfigFile<RiskRulesFile>(services));
        errors.AddRange(ConfigFile<SatellitesFile>(services));
        errors.AddRange(ConfigFile<PluginsFile>(services));
        errors.AddRange(optionsInvalid ? CatalogSecretsOfInvalidOptions(services) : CatalogSecrets(services));
        if (errors.Count > 0 && MissingMainFile(services) is { } hint)
            errors.Add(hint);

        return errors;
    }

    /// <summary>
    /// The checks over a configuration alone: options validation and secrets set directly in configuration. Builds a throwaway
    /// container (never started) over <paramref name="configuration"/>, so it also checks a candidate configuration that is not
    /// the running one (the editor's dry run of <c>marshal.yaml</c>).
    /// </summary>
    public static IReadOnlyList<StartupError> CheckConfiguration(IConfiguration configuration, IDictionary environment)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        MarshalApp.AddMarshalServices(services, configuration, environment);
        using ServiceProvider provider = services.BuildServiceProvider();
        return CheckConfiguration(provider, environment);
    }

    /// <summary>The same checks over the services of a running host; used at startup.</summary>
    public static IReadOnlyList<StartupError> CheckConfiguration(IServiceProvider services, IDictionary environment)
    {
        List<StartupError> errors = [.. Options(services, environment)];

        // Reading an invalid options value throws, so secrets set in configuration are only checked on valid options.
        if (errors.Count == 0)
            errors.AddRange(ConfiguredSecrets(services, environment));

        return errors;
    }

    // IStartupValidator validates every options type registered with ValidateOnStart and aggregates the failures.
    private static IEnumerable<StartupError> Options(IServiceProvider services, IDictionary environment)
    {
        try
        {
            services.GetService<IStartupValidator>()?.Validate();
            return [];
        }
        catch (OptionsValidationException failure)
        {
            return Locate(failure, environment);
        }
        catch (Exception error) when (error is AggregateException or InvalidOperationException or FormatException && Convert(error, environment) is not null)
        {
            return Convert(error, environment)!;
        }
    }

    // Options validation failures name their key. A value the binder cannot convert (a word for a number) throws
    // while the options are read; the key is in the message, the value is not repeated.
    private static List<StartupError>? Convert(Exception error, IDictionary environment)
    {
        List<StartupError> errors = [];
        foreach (Exception leaf in error is AggregateException aggregate ? aggregate.Flatten().InnerExceptions : [error])
        {
            if (leaf is OptionsValidationException validation)
                errors.AddRange(Locate(validation, environment));
            else if (leaf is InvalidOperationException && BinderKey().Match(leaf.Message) is { Success: true } match)
                errors.Add(ConfigurationErrors.Locate($"{KeyPath(match.Groups[1].Value)} has an invalid value.", environment));
            else
                return null;
        }

        return errors;
    }

    // "agent:MaxSteps" -> "agent.maxSteps", the spelling of marshal.yaml.
    private static string KeyPath(string key) =>
        string.Join('.', key.Split(':').Select(segment => segment.Length == 0 || char.IsDigit(segment[0]) ? segment : char.ToLowerInvariant(segment[0]) + segment[1..]));

    [GeneratedRegex(@"^Failed to convert configuration value .* at '([^']+)' to type")]
    private static partial Regex BinderKey();

    private static StartupError? MissingMainFile(IServiceProvider services)
    {
        string directory = services.GetRequiredService<IOptions<PathsOptions>>().Value.Config;
        return File.Exists(Path.Combine(directory, MarshalConfiguration.MainFile))
            ? null
            : new StartupError(MarshalConfiguration.MainFile, null, $"not found in the config directory {directory} (set {MarshalApp.ConfigDirectoryVariable} to the directory that holds it).");
    }

    private static IEnumerable<StartupError> Locate(OptionsValidationException failure, IDictionary environment) =>
        failure.Failures.Select(message => ConfigurationErrors.Locate(message, environment));

    private static IEnumerable<StartupError> MainFileSecrets(IServiceProvider services)
    {
        string path = Path.Combine(services.GetRequiredService<IOptions<PathsOptions>>().Value.Config, MarshalConfiguration.MainFile);
        if (!File.Exists(path))
            return [];

        Result<IReadOnlyList<ConfigSecretFinding>> scan = services.GetRequiredService<IConfigSecretScanner>().Scan(MarshalConfiguration.MainFile, File.ReadAllText(path));
        if (scan.IsFailure)
            return [FromFileMessage(MarshalConfiguration.MainFile, scan.Error.Message)];

        return scan.Value.Select(finding => new StartupError(finding.File, finding.KeyPath, finding.Problem));
    }

    private static IEnumerable<StartupError> ConfigFile<T>(IServiceProvider services)
        where T : class, new()
    {
        Result<YamlConfigFile<T>> loaded = services.GetRequiredService<Result<YamlConfigFile<T>>>();
        return loaded.IsSuccess ? [] : [FromFileMessage(null, loaded.Error.Message)];
    }

    // Invalid server, skill and template files are skipped at runtime; only a literal secret in one stops startup.
    private static IEnumerable<StartupError> CatalogSecrets(IServiceProvider services) =>
        services.GetRequiredService<IMcpServerCatalog>().Errors
            .Concat(services.GetRequiredService<ISkillCatalog>().Errors)
            .Concat(services.GetRequiredService<ITemplateCatalog>().Errors)
            .Where(error => error.LiteralSecret)
            .Select(error => FromFileMessage(error.File, error.Message));

    // The catalogs read options while they are built, and an invalid options value throws there. Those failures are the
    // errors reported above, not a crash: report them once and check what can still be checked.
    private static IEnumerable<StartupError> CatalogSecretsOfInvalidOptions(IServiceProvider services)
    {
        try
        {
            return [.. CatalogSecrets(services)];
        }
        catch (Exception error) when (error is OptionsValidationException or AggregateException or InvalidOperationException or FormatException)
        {
            return [];
        }
    }

    private static IEnumerable<StartupError> ConfiguredSecrets(IServiceProvider services, IDictionary environment) =>
        SecretBoundOptions.All(services)
            .SelectMany(bound => SecretBinder.FindConfigured(bound.Options, bound.Path))
            .Select(path => ConfigurationErrors.Locate($"{path} must not be set in configuration. Store the value as a secret and reference it by name.", environment));

    // Config file errors start with "<file>: "; the file becomes the source.
    private static StartupError FromFileMessage(string? file, string message)
    {
        int separator = message.IndexOf(": ", StringComparison.Ordinal);
        string prefix = separator < 0 ? "" : message[..separator];
        if (separator > 0 && !prefix.Contains(' ', StringComparison.Ordinal) && (file is null || prefix == file))
            return new StartupError(prefix, null, message[(separator + 2)..]);

        return new StartupError(file ?? MarshalConfiguration.MainFile, null, message);
    }
}
