using System.Collections;
using System.Text;
using Marshal.Core.Configuration.Editing;
using YamlDotNet.Core;

namespace Marshal.Api.Configuration;

/// <summary>
/// Value sources of <c>marshal.yaml</c> keys. Mirrors the layering of <see cref="MarshalConfiguration"/> (default, file,
/// <c>MARSHAL__</c> variable) from the flattened file and the variables the process started with, so it needs no access to
/// the providers. It keeps a snapshot of the flattened file taken at construction (startup); because the file is not
/// reloaded, a key whose value in the current file differs from the snapshot only applies after a restart.
/// </summary>
public sealed class ConfigurationRootValueSources : IConfigValueSources
{
    private readonly string _mainFile;
    private readonly Dictionary<string, string> _snapshot;
    private readonly Dictionary<string, string> _variables = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Takes the startup snapshot of <c>marshal.yaml</c> in <paramref name="configDirectory"/> and of the variables in <paramref name="environment"/>.</summary>
    public ConfigurationRootValueSources(string configDirectory, IDictionary environment)
    {
        _mainFile = Path.Combine(Path.GetFullPath(configDirectory), MarshalConfiguration.MainFile);
        _snapshot = Flatten(_mainFile) ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in environment)
        {
            if (entry.Key is string name && MarshalConfiguration.KeyOf(name) is { } key)
                _variables[key] = name;
        }
    }

    /// <inheritdoc />
    public ConfigValueSource Source(string key)
    {
        if (_variables.TryGetValue(key, out string? variable))
            return new ConfigValueSource(key, ConfigValueOrigin.Variable, variable);
        return _snapshot.ContainsKey(key)
            ? new ConfigValueSource(key, ConfigValueOrigin.File, null)
            : new ConfigValueSource(key, ConfigValueOrigin.Default, null);
    }

    /// <inheritdoc />
    public IReadOnlyList<ConfigValueSource> Sources() =>
        [.. _snapshot.Keys.Concat(_variables.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).Select(Source)];

    /// <inheritdoc />
    public IReadOnlyList<string> RestartPending()
    {
        // A file an outside edit made unreadable cannot be compared; the next save of it reports the problem.
        Dictionary<string, string>? current = Flatten(_mainFile);
        if (current is null)
            return [];

        return
        [
            .. _snapshot.Keys.Concat(current.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(key => _snapshot.GetValueOrDefault(key) != current.GetValueOrDefault(key))
                .Order(StringComparer.OrdinalIgnoreCase),
        ];
    }

    // Leaf values by key; an empty dictionary for a missing file, null when the file is not valid YAML.
    private static Dictionary<string, string>? Flatten(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(path))
            return values;

        try
        {
            IConfiguration configuration = new ConfigurationBuilder().AddYamlStream(new MemoryStream(Encoding.UTF8.GetBytes(File.ReadAllText(path)))).Build();
            foreach (KeyValuePair<string, string?> entry in configuration.AsEnumerable())
            {
                if (entry.Value is not null)
                    values[entry.Key] = entry.Value;
            }

            return values;
        }
        catch (Exception error) when (error is FormatException or YamlException or IOException)
        {
            return null;
        }
    }
}
