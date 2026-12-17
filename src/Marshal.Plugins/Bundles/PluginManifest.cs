using System.Text.Json;
using Marshal.Abstractions.Tools;

namespace Marshal.Plugins.Bundles;

/// <summary>
/// A valid <c>plugin.yaml</c>: what the plugin may do.
/// </summary>
/// <param name="Id">Plugin id, equal to its folder name.</param>
/// <param name="Namespace">Namespace of its tools: the id, or a reserved capability name for a bundled plugin.</param>
/// <param name="Name">Display name.</param>
/// <param name="Version">The author's version text; shown, never interpreted.</param>
/// <param name="Description">One line about the plugin, also the description of its tool namespace.</param>
/// <param name="Connections">Servers the plugin may talk to.</param>
/// <param name="Settings">Values the user can set.</param>
/// <param name="Tools">Tools the plugin offers.</param>
public sealed record PluginManifest(
    string Id,
    string Namespace,
    string Name,
    string Version,
    string Description,
    IReadOnlyList<PluginConnection> Connections,
    IReadOnlyList<PluginSetting> Settings,
    IReadOnlyList<PluginToolManifest> Tools)
{
    /// <summary>File name of the manifest in the plugin folder.</summary>
    public const string FileName = "plugin.yaml";

    /// <summary>File name of the script in the plugin folder.</summary>
    public const string ScriptFileName = "plugin.js";

    /// <summary>Versions of the manifest and script contract this Marshal version runs.</summary>
    public static IReadOnlyList<int> SupportedApiVersions { get; } = [1];
}

/// <summary>A server the plugin may talk to.</summary>
/// <param name="Name">Name scripts use.</param>
/// <param name="Url">Fixed <c>https</c> URL; null when the user sets it.</param>
/// <param name="Auth">How Marshal authenticates the requests.</param>
public sealed record PluginConnection(string Name, Uri? Url, PluginAuth Auth);

/// <summary>Kind of authentication of a connection.</summary>
public enum PluginAuthType
{
    /// <summary>No credentials.</summary>
    None,

    /// <summary>A request header built from the format.</summary>
    Header,

    /// <summary>HTTP Basic with the user's <c>username</c> and the secret as password.</summary>
    Basic,

    /// <summary>A query parameter built from the format.</summary>
    Query,
}

/// <summary>How a connection authenticates.</summary>
/// <param name="Type">Kind of authentication.</param>
/// <param name="Name">Header or query parameter name.</param>
/// <param name="Format">Value with the placeholders <c>{secret}</c> and <c>{settings.&lt;key&gt;}</c>.</param>
public sealed record PluginAuth(PluginAuthType Type, string? Name, string Format)
{
    /// <summary>The secret alone.</summary>
    public const string SecretPlaceholder = "{secret}";

    /// <summary>No authentication.</summary>
    public static PluginAuth None { get; } = new(PluginAuthType.None, null, "");
}

/// <summary>Type of a plugin setting.</summary>
public enum PluginSettingType
{
    /// <summary><c>string</c>.</summary>
    Text,

    /// <summary><c>number</c>, with optional decimals.</summary>
    Number,

    /// <summary><c>integer</c>.</summary>
    WholeNumber,

    /// <summary><c>boolean</c>.</summary>
    Flag,
}

/// <summary>A value the user can set.</summary>
/// <param name="Key">Key in the user's settings and in <c>marshal.settings</c>.</param>
/// <param name="Type">Its type.</param>
/// <param name="Description">What it does.</param>
/// <param name="Default">Value when the user sets none; null makes the setting required.</param>
public sealed record PluginSetting(string Key, PluginSettingType Type, string Description, JsonElement? Default)
{
    /// <summary>True when the plugin needs a value from the user.</summary>
    public bool IsRequired => Default is null;
}

/// <summary>A tool the plugin offers; missing manifest values already replaced by the cautious choice.</summary>
/// <param name="Name">Name without the namespace, also the name of the exported function.</param>
/// <param name="Description">Description for the model.</param>
/// <param name="Parameters">JSON schema of the arguments.</param>
/// <param name="Tier">Default tier.</param>
/// <param name="TrustedOutput">True when results and error text are not third-party content.</param>
/// <param name="Methods">HTTP methods the tool may send.</param>
/// <param name="Persists">True when declared, and always when <paramref name="Methods"/> has anything but <c>GET</c>.</param>
/// <param name="Fillers">Line per language spoken while the tool runs.</param>
public sealed record PluginToolManifest(
    string Name,
    string Description,
    JsonElement Parameters,
    RiskTier Tier,
    bool TrustedOutput,
    IReadOnlyList<string> Methods,
    bool Persists,
    IReadOnlyDictionary<string, string> Fillers);
