using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// A read-only view of a YAML file by dotted path (<c>models.fast.model</c>), for <see cref="SetupStateReader"/>. A missing or
/// differently shaped key reads as empty: an install is read as far as it can be understood, never refused for an unknown key.
/// </summary>
internal sealed class ConfigDocument
{
    private readonly YamlNode? _root;

    private ConfigDocument(YamlNode? root) => _root = root;

    public static ConfigDocument Empty { get; } = new(null);

    /// <summary>Null when the text is no valid YAML.</summary>
    public static ConfigDocument? Parse(string text)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(text));
            return new ConfigDocument(stream.Documents.Count > 0 ? stream.Documents[0].RootNode : null);
        }
        catch (YamlException)
        {
            return null;
        }
    }

    public YamlNode? Node(string path)
    {
        YamlNode? node = _root;
        foreach (string segment in path.Length == 0 ? Array.Empty<string>() : path.Split('.'))
        {
            // "providers[0]": the key, then the item of its sequence.
            int bracket = segment.IndexOf('[', StringComparison.Ordinal);
            string key = bracket < 0 ? segment : segment[..bracket];
            if (node is not YamlMappingNode mapping || !mapping.Children.TryGetValue(new YamlScalarNode(key), out node))
                return null;
            if (bracket >= 0)
            {
                if (node is not YamlSequenceNode sequence || !int.TryParse(segment[(bracket + 1)..^1], out int index) || index >= sequence.Children.Count)
                    return null;
                node = sequence.Children[index];
            }
        }

        return node;
    }

    /// <summary>The scalar at <paramref name="path"/>, or empty.</summary>
    public string Text(string path) => Node(path) is YamlScalarNode scalar ? scalar.Value ?? "" : "";

    /// <summary>The value as plain objects: strings, lists and dictionaries, for comparing with what the installer would write.</summary>
    public object? Plain(string path) => Node(path) is { } node ? ConfigValues.FromNode(node) : null;

    public bool Has(string path) => Node(path) is not null;

    public bool Flag(string path) => Text(path).Equals("true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The entries of the mapping at <paramref name="path"/>, by key.</summary>
    public IEnumerable<(string Key, ConfigDocument Value)> Entries(string path) =>
        Node(path) is YamlMappingNode mapping
            ? mapping.Children.Where(pair => pair.Key is YamlScalarNode).Select(pair => (((YamlScalarNode)pair.Key).Value ?? "", new ConfigDocument(pair.Value)))
            : [];

    /// <summary>The items of the sequence at <paramref name="path"/>.</summary>
    public IEnumerable<ConfigDocument> Items(string path) =>
        Node(path) is YamlSequenceNode sequence ? sequence.Children.Select(child => new ConfigDocument(child)) : [];

    /// <summary>The scalars of the sequence at <paramref name="path"/>.</summary>
    public IEnumerable<string> List(string path) =>
        Items(path).Select(item => item.Text("")).Where(value => value.Length > 0);
}
