using System.Text.Json;
using Marshal.Abstractions.Secrets;
using Marshal.Plugins.Bundles;

namespace Marshal.Plugins.Settings;

/// <summary>
/// The effective configuration of a plugin: the manifest's declarations filled with the user's values.
/// </summary>
/// <param name="Enabled">False when the user turned the plugin off.</param>
/// <param name="Connections">Usable connections by name; one without a URL is left out and named in <paramref name="Missing"/>.</param>
/// <param name="Settings">Typed values by key, defaults included.</param>
/// <param name="Missing">Keys the user still has to set, relative to the plugin's section.</param>
/// <param name="Problems">Values that do not fit the manifest.</param>
public sealed record PluginConfiguration(
    bool Enabled,
    IReadOnlyDictionary<string, PluginConnectionConfiguration> Connections,
    IReadOnlyDictionary<string, JsonElement> Settings,
    IReadOnlyList<string> Missing,
    IReadOnlyList<PluginProblem> Problems)
{
    /// <summary>True when the plugin can run with these values.</summary>
    public bool IsComplete => Missing.Count == 0 && Problems.Count == 0;

    /// <summary>Checks <paramref name="values"/> against <paramref name="manifest"/>; null means that the user set nothing.</summary>
    public static PluginConfiguration Resolve(PluginManifest manifest, PluginUserValues? values)
    {
        values ??= new PluginUserValues(PluginsFile.FileName, $"plugins.{manifest.Id}", true, new Dictionary<string, PluginConnectionEntry>(), new Dictionary<string, string?>());
        List<string> missing = [];
        List<PluginProblem> problems = [];

        foreach (string unknown in values.Connections.Keys.Except(manifest.Connections.Select(connection => connection.Name), StringComparer.Ordinal))
            Reject($"connections.{unknown}", "is not a connection of this plugin.");

        var connections = new Dictionary<string, PluginConnectionConfiguration>(StringComparer.Ordinal);
        foreach (PluginConnection declared in manifest.Connections)
        {
            if (ResolveConnection(declared, values.Connections.GetValueOrDefault(declared.Name) ?? new PluginConnectionEntry()) is { } connection)
                connections[declared.Name] = connection;
        }

        foreach (string unknown in values.Settings.Keys.Except(manifest.Settings.Select(setting => setting.Key), StringComparer.Ordinal))
            Reject($"settings.{unknown}", "is not a setting of this plugin.");

        var settings = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (PluginSetting declared in manifest.Settings)
        {
            if (values.Settings.GetValueOrDefault(declared.Key) is { } text)
            {
                if (PluginSettingValue.Parse(declared.Type, text) is { } parsed)
                    settings[declared.Key] = parsed;
                else
                    Reject($"settings.{declared.Key}", $"must be {PluginSettingValue.Describe(declared.Type)}.");
            }
            else if (declared.Default is { } value)
            {
                settings[declared.Key] = value;
            }
            else
            {
                missing.Add($"settings.{declared.Key}");
            }
        }

        return new PluginConfiguration(values.Enabled, connections, settings, missing, problems);

        void Reject(string key, string message) => problems.Add(new PluginProblem(values.File, $"{values.KeyPrefix}.{key}", null, null, message));

        PluginConnectionConfiguration? ResolveConnection(PluginConnection declared, PluginConnectionEntry entry)
        {
            string key = $"connections.{declared.Name}";
            Uri? url = declared.Url;
            if (entry.Url is not null)
            {
                if (declared.Url is not null)
                    Reject($"{key}.url", "cannot be set; the plugin fixes this URL.");
                else if (PluginUrl.TryParse(entry.Url, out url) is { } problem)
                    Reject($"{key}.url", problem);
            }
            else if (url is null)
            {
                missing.Add($"{key}.url");
            }

            bool authenticates = declared.Auth.Type != PluginAuthType.None;
            if (entry.AuthSecret is not null && !authenticates)
                Reject($"{key}.authSecret", "cannot be set; this connection does not authenticate.");
            else if (entry.AuthSecret is null && authenticates)
                missing.Add($"{key}.authSecret");

            bool basic = declared.Auth.Type == PluginAuthType.Basic;
            if (entry.Username is not null && !basic)
                Reject($"{key}.username", "cannot be set; this connection does not use basic authentication.");
            else if (string.IsNullOrEmpty(entry.Username) && basic)
                missing.Add($"{key}.username");

            string? fingerprint = CertificateFingerprint.Normalize(entry.CertificateFingerprint);
            if (entry.CertificateFingerprint is not null && fingerprint is null)
                Reject($"{key}.certificateFingerprint", "must be a SHA-256 fingerprint.");
            else if (fingerprint is not null && url is { Scheme: not "https" })
                Reject($"{key}.certificateFingerprint", "needs an https URL.");

            if (url is null)
                return null;

            SecretName? secret = SecretName.IsValid(entry.AuthSecret) ? SecretName.Create(entry.AuthSecret).Value : null;
            return new PluginConnectionConfiguration(declared.Name, WithTrailingSlash(url), declared.Auth, secret, entry.Username, fingerprint);
        }
    }

    private static Uri WithTrailingSlash(Uri url) => url.AbsolutePath.EndsWith('/') ? url : new Uri($"{url.AbsoluteUri}/");
}

/// <summary>A connection with the values it is used with.</summary>
/// <param name="Name">Name scripts use.</param>
/// <param name="Url">Base URL, ending with a slash.</param>
/// <param name="Auth">How requests are authenticated.</param>
/// <param name="Secret">Name of the secret; null without authentication.</param>
/// <param name="Username">User name for basic authentication.</param>
/// <param name="CertificateFingerprint">Pinned certificate as 64 uppercase hex digits; null for standard validation.</param>
public sealed record PluginConnectionConfiguration(string Name, Uri Url, PluginAuth Auth, SecretName? Secret, string? Username, string? CertificateFingerprint);
