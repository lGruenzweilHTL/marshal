using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Configuration.Migrations;

/// <summary>
/// 0.3.0: an MCP server whose address ends in <c>/api/mcp</c> (Home Assistant's main address) moves to
/// <c>/api/mcp/assist</c>, which offers only the entities exposed to Assist. Only Home Assistant's server changes: the
/// one with <c>id: ha</c>, or one whose address has the scheme, host and port of <c>ha.url</c> in marshal.yaml. Other
/// products use the same path, so other servers, other paths and files that are not valid YAML stay as they are.
/// </summary>
public sealed class ExposedOnlyHomeAssistantMcpMigration : IConfigMigration
{
    private const string MainPath = "/api/mcp";

    public Version To => new(0, 3, 0);

    public string Name => "ha-mcp-exposed-only";

    public Result<IReadOnlyList<string>> Apply(ConfigFolder folder, IYamlPatcher patcher)
    {
        var changes = new List<string>();
        Uri? haOrigin = HaOrigin(folder.Read("marshal.yaml"));
        foreach (string path in folder.Paths.Order(StringComparer.Ordinal))
        {
            if (!path.StartsWith("mcp/", StringComparison.Ordinal) || !path.EndsWith(".yaml", StringComparison.Ordinal))
                continue;

            if (NewAddress(folder.Read(path)!, haOrigin) is not { } address)
                continue;

            Result<string> patched = patcher.Apply(folder.Read(path)!, [new YamlSetOperation("url", address)]);
            if (patched.IsFailure)
                return patched.Error;

            folder.Write(path, patched.Value);
            changes.Add($"{path}: url now {address}");
        }

        return changes;
    }

    /// <summary>The exposed-only address for a server file that uses the main address; otherwise null.</summary>
    private static string? NewAddress(string text, Uri? haOrigin)
    {
        Result<JsonNode?> parsed = YamlJson.Parse(text);
        if (parsed.IsFailure || parsed.Value is not JsonObject root || root["url"] is not JsonValue value || !value.TryGetValue(out string? url))
            return null;

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? address) || address.Scheme is not ("http" or "https") || !address.AbsolutePath.TrimEnd('/').EndsWith(MainPath, StringComparison.Ordinal))
            return null;

        bool isHa = root["id"] is JsonValue id && id.TryGetValue(out string? idText) && idText == "ha";
        if (!isHa && !(haOrigin is not null && SameOrigin(address, haOrigin)))
            return null;

        return new UriBuilder(address) { Path = address.AbsolutePath.TrimEnd('/') + "/assist" }.Uri.ToString();
    }

    /// <summary>The address in <c>ha.url</c> of marshal.yaml; null when there is none or it is not an http(s) address.</summary>
    private static Uri? HaOrigin(string? marshalYaml)
    {
        if (marshalYaml is null)
            return null;

        Result<JsonNode?> parsed = YamlJson.Parse(marshalYaml);
        if (parsed.IsFailure || parsed.Value is not JsonObject root || root["ha"] is not JsonObject ha || ha["url"] is not JsonValue value || !value.TryGetValue(out string? url))
            return null;

        return Uri.TryCreate(url, UriKind.Absolute, out Uri? address) && address.Scheme is "http" or "https" ? address : null;
    }

    private static bool SameOrigin(Uri left, Uri right) =>
        string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(left.Host, right.Host, StringComparison.OrdinalIgnoreCase)
        && left.Port == right.Port;
}
