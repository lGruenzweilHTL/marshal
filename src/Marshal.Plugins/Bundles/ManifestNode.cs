using System.Globalization;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Marshal.Plugins.Bundles;

/// <summary>
/// A node of the manifest with its key path, collecting problems with their position instead of throwing.
/// </summary>
internal sealed class ManifestNode(YamlNode node, string path, Mark position, List<PluginProblem> problems)
{
    private const int MaxDepth = 32;

    public string Path => path;

    /// <summary>The scalar text, or null when the node is not a scalar.</summary>
    public string? Text => (node as YamlScalarNode)?.Value;

    /// <summary>True when the node is a sequence.</summary>
    public bool IsList => node is YamlSequenceNode;

    /// <summary>The entries when the node is a mapping; otherwise null and a problem.</summary>
    public IReadOnlyList<(string Key, ManifestNode Value)>? Entries()
    {
        if (node is not YamlMappingNode mapping)
        {
            Reject("must be a mapping.");
            return null;
        }

        var entries = new List<(string, ManifestNode)>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach ((YamlNode key, YamlNode value) in mapping.Children)
        {
            if (key is not YamlScalarNode { Value: { } name })
            {
                new ManifestNode(key, path, key.Start, problems).Reject("has a key that is not text.");
                continue;
            }

            // YAML tells 'a' and '!!str a' apart, a reader does not.
            var entry = new ManifestNode(value, path.Length == 0 ? name : $"{path}.{name}", key.Start, problems);
            if (names.Add(name))
                entries.Add((name, entry));
            else
                entry.Reject("is there twice.");
        }

        return entries;
    }

    /// <summary>The items when the node is a sequence; otherwise null and a problem.</summary>
    public IReadOnlyList<ManifestNode>? Items()
    {
        if (node is YamlSequenceNode sequence)
            return [.. sequence.Children.Select((item, index) => new ManifestNode(item, $"{path}[{index}]", item.Start, problems))];

        Reject("must be a list.");
        return null;
    }

    /// <summary>The entries by key, with a problem for every key that is not in <paramref name="known"/>.</summary>
    public Dictionary<string, ManifestNode>? Fields(params string[] known)
    {
        if (Entries() is not { } entries)
            return null;

        var fields = new Dictionary<string, ManifestNode>(StringComparer.Ordinal);
        foreach ((string key, ManifestNode value) in entries)
        {
            if (known.Contains(key, StringComparer.Ordinal))
                fields[key] = value;
            else
                value.Reject($"is not a known key; known: {string.Join(", ", known)}.");
        }

        return fields;
    }

    /// <summary><c>true</c> or <c>false</c>; null and a problem otherwise.</summary>
    public bool? Boolean()
    {
        if (Scalar() is JsonValue value && value.TryGetValue(out bool flag))
            return flag;

        Reject("must be true or false.");
        return null;
    }

    /// <summary>Adds a problem at this node.</summary>
    public void Reject(string message) =>
        problems.Add(new PluginProblem(PluginManifest.FileName, path.Length == 0 ? null : path, (int)position.Line, (int)position.Column, message));

    /// <summary>Adds a problem for a key this mapping lacks, at the mapping's position.</summary>
    public void RejectMissing(string key) =>
        problems.Add(new PluginProblem(PluginManifest.FileName, path.Length == 0 ? key : $"{path}.{key}", (int)position.Line, (int)position.Column, "is required."));

    /// <summary>The node as JSON; plain scalars get their YAML 1.2 type, quoted ones stay text.</summary>
    public JsonNode? ToJson() => ToJson(0);

    /// <summary>The scalar as JSON value; null for <c>null</c> and for anything but a scalar.</summary>
    public JsonValue? Scalar() => node is YamlScalarNode scalar ? ScalarJson(scalar) : null;

    private JsonNode? ToJson(int depth)
    {
        if (depth > MaxDepth)
        {
            Reject($"is nested deeper than {MaxDepth} levels.");
            return null;
        }

        return node switch
        {
            YamlScalarNode scalar => ScalarJson(scalar),
            YamlSequenceNode => new JsonArray([.. Items()!.Select(item => item.ToJson(depth + 1))]),
            YamlMappingNode => new JsonObject(Entries()!.Select(entry => KeyValuePair.Create(entry.Key, entry.Value.ToJson(depth + 1)))),
            _ => null,
        };
    }

    private static JsonValue? ScalarJson(YamlScalarNode scalar)
    {
        string text = scalar.Value ?? "";
        if (scalar.Style != ScalarStyle.Plain)
            return JsonValue.Create(text);

        return text switch
        {
            "" or "~" or "null" => null,
            "true" => JsonValue.Create(true),
            "false" => JsonValue.Create(false),
            _ when long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer) => JsonValue.Create(integer),
            _ when IsNumber(text) && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) && double.IsFinite(number) => JsonValue.Create(number),
            _ => JsonValue.Create(text),
        };
    }

    private static bool IsNumber(string text) => text.Any(char.IsAsciiDigit) && text.All(character => char.IsAsciiDigit(character) || character is '.' or '-' or '+' or 'e' or 'E');
}
