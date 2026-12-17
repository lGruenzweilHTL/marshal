using Marshal.Abstractions;
using Marshal.Abstractions.Secrets;
using Marshal.Abstractions.Tools;
using Marshal.Plugins.Bundles;

namespace Marshal.Plugins.Settings;

/// <summary>
/// <c>/config/plugins.yaml</c>: the user's values per plugin. Checked here without the manifests; whether the values fit
/// a plugin is checked per plugin (<see cref="PluginConfiguration.Resolve"/>), so one wrong value stops only that plugin.
/// </summary>
public sealed class PluginsFile
{
    /// <summary>File name in the config directory.</summary>
    public const string FileName = "plugins.yaml";

    /// <summary>Values by plugin id.</summary>
    public Dictionary<string, PluginUserEntry?> Plugins { get; set; } = [];

    /// <summary>Checks the file; <paramref name="bundled"/> names, per bundled plugin, where it is configured instead.</summary>
    public static Result Validate(PluginsFile file, IReadOnlyDictionary<string, string> bundled)
    {
        foreach ((string id, PluginUserEntry? entry) in file.Plugins ?? [])
        {
            if (!ToolId.IsValidNamespace(id))
                return Invalid($"plugins.{id} is not a plugin id; it must match [a-z][a-z0-9]*.");
            if (bundled.TryGetValue(id, out string? section))
                return Invalid($"plugins.{id} is a plugin that is part of Marshal; configure it in {section}.");

            foreach ((string name, PluginConnectionEntry? connection) in entry?.Connections ?? [])
            {
                string path = $"plugins.{id}.connections.{name}";
                if (connection?.Url is not null && PluginUrl.TryParse(connection.Url, out _) is { } problem)
                    return Invalid($"{path}.url {problem}");
                if (connection?.AuthSecret is not null && !SecretName.IsValid(connection.AuthSecret))
                    return Invalid($"{path}.authSecret must name a secret.");
                if (connection?.CertificateFingerprint is not null && CertificateFingerprint.Normalize(connection.CertificateFingerprint) is null)
                    return Invalid($"{path}.certificateFingerprint must be a SHA-256 fingerprint (32 hex pairs with colons).");
            }
        }

        return Result.Success();
    }

    /// <summary>The values for a plugin; null when the file has none.</summary>
    public PluginUserValues? ValuesOf(string pluginId)
    {
        if (Plugins is not { } plugins || !plugins.TryGetValue(pluginId, out PluginUserEntry? entry))
            return null;

        entry ??= new PluginUserEntry();
        return new PluginUserValues(
            FileName,
            $"plugins.{pluginId}",
            entry.Enabled,
            (entry.Connections ?? []).ToDictionary(pair => pair.Key, pair => pair.Value ?? new PluginConnectionEntry(), StringComparer.Ordinal),
            entry.Settings ?? []);
    }

    private static Error Invalid(string message) => new("config.invalid", message, ErrorType.Validation);
}

/// <summary>The user's values for one plugin.</summary>
public sealed class PluginUserEntry
{
    /// <summary>False turns the plugin off and keeps its approval.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Values by connection name.</summary>
    public Dictionary<string, PluginConnectionEntry?>? Connections { get; set; }

    /// <summary>Values by setting key.</summary>
    public Dictionary<string, string?>? Settings { get; set; }
}

/// <summary>The user's values for one connection.</summary>
public sealed class PluginConnectionEntry
{
    /// <summary>Base URL; only for connections without a fixed URL.</summary>
    public string? Url { get; set; }

    /// <summary>Name of the secret with the token, key or password.</summary>
    public string? AuthSecret { get; set; }

    /// <summary>User name for basic authentication.</summary>
    public string? Username { get; set; }

    /// <summary>SHA-256 fingerprint of a self-signed certificate.</summary>
    public string? CertificateFingerprint { get; set; }
}
