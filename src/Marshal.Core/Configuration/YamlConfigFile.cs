using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;
using Microsoft.Extensions.Logging;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Marshal.Core.Configuration;

/// <summary>
/// Factory for <see cref="YamlConfigFile{T}"/>.
/// </summary>
public static class YamlConfigFile
{
    private static readonly IDeserializer _deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    /// <summary>
    /// Checks the text of a file the way a load does (secret scan, deserialize, validate) and returns every error with its
    /// key path and line. The first failure is the error a load reports.
    /// </summary>
    public static ConfigTextValidation<T> ValidateText<T>(string fileName, string yaml, IConfigSecretScanner scanner, Func<T, Result> validate)
        where T : class, new()
    {
        Result<IReadOnlyList<ConfigSecretFinding>> scan = scanner.Scan(fileName, yaml);
        if (scan.IsFailure)
        {
            ConfigValidationError syntax = YamlKeyLocator.SyntaxError(yaml) ?? new ConfigValidationError(null, null, null, "is not valid YAML.");
            return ConfigTextValidation.Invalid<T>(scan.Error, [syntax]);
        }

        if (scan.Value.Count > 0)
        {
            var secretError = new Error("config.literal_secret", string.Join(" ", scan.Value), ErrorType.Validation);
            return ConfigTextValidation.Invalid<T>(secretError, [.. scan.Value.Select(finding => ConfigErrors.FromFinding(finding, yaml))]);
        }

        T? value;
        try
        {
            value = _deserializer.Deserialize<T?>(yaml);
        }
        catch (YamlException exception)
        {
            return ConfigTextValidation.Invalid<T>(
                new Error("config.invalid_yaml", $"{fileName}: invalid value at line {exception.Start.Line}: {exception.Message}", ErrorType.Validation),
                [new ConfigValidationError(null, (int)exception.Start.Line, (int)exception.Start.Column, exception.Message)]);
        }

        value ??= new T();
        Result valid = validate(value);
        if (valid.IsSuccess)
            return ConfigTextValidation.Valid(value);

        return ConfigTextValidation.Invalid<T>(valid.Error with { Message = $"{fileName}: {valid.Error.Message}" }, [ConfigErrors.FromMessage(valid.Error.Message, yaml)]);
    }

    /// <summary>Loads the file (missing = defaults) and starts watching it. Throws when the first load fails.</summary>
    public static YamlConfigFile<T> Load<T>(string path, IConfigSecretScanner scanner, Func<T, Result> validate, ILogger logger, bool watch = true)
        where T : class, new()
    {
        ConfigDirectoryWatcher? watcher = watch ? new ConfigDirectoryWatcher(Path.GetDirectoryName(Path.GetFullPath(path))!) : null;
        return Initialize(new YamlConfigFile<T>(path, scanner, validate, logger, watcher, Path.GetFileName(path), watcher));
    }

    /// <summary>
    /// Loads <paramref name="relativePath"/> under the directory of <paramref name="watcher"/>, watched through it.
    /// A failing first load returns its error (prefixed with the file name), so startup can report it with the others.
    /// </summary>
    public static Result<YamlConfigFile<T>> TryLoad<T>(string directory, string relativePath, IConfigWatcher watcher, IConfigSecretScanner scanner, Func<T, Result> validate, ILogger logger)
        where T : class, new() =>
        TryInitialize(new YamlConfigFile<T>(Path.Combine(directory, relativePath), scanner, validate, logger, watcher, relativePath, ownedWatcher: null));

    private static YamlConfigFile<T> Initialize<T>(YamlConfigFile<T> file)
        where T : class, new()
    {
        Result<YamlConfigFile<T>> loaded = TryInitialize(file);
        return loaded.IsSuccess ? loaded.Value : throw new InvalidOperationException(loaded.Error.Message);
    }

    private static Result<YamlConfigFile<T>> TryInitialize<T>(YamlConfigFile<T> file)
        where T : class, new()
    {
        Result first = file.Initialize();
        if (first.IsSuccess)
            return file;

        file.Dispose();
        return first.Error;
    }
}
