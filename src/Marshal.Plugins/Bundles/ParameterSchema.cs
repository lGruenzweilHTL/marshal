using System.Text.Json;

namespace Marshal.Plugins.Bundles;

/// <summary>
/// Checks the JSON schema of a tool's arguments. A model provider refuses a whole request because of one malformed
/// schema, so a mistake here would break every turn that offers the tool. Keywords not named here are passed on.
/// </summary>
internal static class ParameterSchema
{
    private static readonly string[] _types = ["object", "array", "string", "number", "integer", "boolean", "null"];

    /// <summary>Adds a problem for everything in <paramref name="schema"/> that is no valid JSON schema.</summary>
    public static void Check(ManifestNode schema)
    {
        if (schema.Entries() is not { } entries)
            return;

        HashSet<string>? properties = null;
        ManifestNode? required = null;
        foreach ((string key, ManifestNode value) in entries)
        {
            switch (key)
            {
                case "type":
                    CheckType(value);
                    break;
                case "properties":
                    properties = CheckProperties(value);
                    break;
                case "required":
                    required = value;
                    break;
                case "items" or "not":
                    Check(value);
                    break;
                case "additionalProperties" when !IsBoolean(value):
                    Check(value);
                    break;
                case "anyOf" or "oneOf" or "allOf":
                    foreach (ManifestNode option in FilledList(value))
                        Check(option);
                    break;
                case "enum":
                    FilledList(value);
                    break;
                case "description" when TextOf(value) is null:
                    value.Reject("must be text.");
                    break;
            }
        }

        foreach (ManifestNode name in required?.Items() ?? [])
        {
            if (TextOf(name) is not { } text || properties?.Contains(text) != true)
                name.Reject("must be the name of one of the properties.");
        }
    }

    private static void CheckType(ManifestNode node)
    {
        IReadOnlyList<ManifestNode> names = node.IsList ? FilledList(node) : [node];
        foreach (ManifestNode name in names)
        {
            if (!_types.Contains(TextOf(name), StringComparer.Ordinal))
                name.Reject($"must be one of {string.Join(", ", _types)}; write 'null' in quotes.");
        }
    }

    private static HashSet<string> CheckProperties(ManifestNode node)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string name, ManifestNode schema) in node.Entries() ?? [])
        {
            names.Add(name);
            Check(schema);
        }

        return names;
    }

    private static IReadOnlyList<ManifestNode> FilledList(ManifestNode node)
    {
        if (node.Items() is not { } items)
            return [];
        if (items.Count == 0)
            node.Reject("must not be empty.");
        return items;
    }

    private static string? TextOf(ManifestNode node) => node.Scalar() is { } value && value.TryGetValue(out string? text) ? text : null;

    private static bool IsBoolean(ManifestNode node) => node.Scalar()?.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
}
