using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using SyntaxNode = YamlDotNet.RepresentationModel.YamlNode;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// Finds the position of a key path (<c>rules[2].tier</c>, <c>satellites.assist_satellite.kitchen.verbosity</c>) in YAML
/// text, and splits a validation message that starts with a key path. Keys with dots are matched as they are.
/// </summary>
public static class YamlKeyLocator
{
    /// <summary>
    /// Line and column (both 1-based) of the key named by <paramref name="keyPath"/>. When the last segments do not exist
    /// (a missing required key), the position of the nearest existing parent. <c>null</c> when the text does not parse.
    /// </summary>
    public static (int Line, int Column)? Find(string yaml, string keyPath)
    {
        SyntaxNode? root = Root(yaml);
        if (root is null)
            return null;

        Mark mark = Walk(root, keyPath, root.Start);
        return ((int)mark.Line, (int)mark.Column);
    }

    /// <summary>The line and column of a key path in text, or nulls when it cannot be found.</summary>
    public static (int? Line, int? Column) FindOrNull(string yaml, string? keyPath, int lineOffset = 0)
    {
        if (keyPath is null || Find(yaml, keyPath) is not { } position)
            return (null, null);

        return (position.Line + lineOffset, position.Column);
    }

    /// <summary>
    /// Splits <c>"risk[0].tier must be safe."</c> into the key path and <c>"must be safe."</c>; a message that does not start
    /// with a dotted or indexed key path has no path.
    /// </summary>
    public static (string? Path, string Message) SplitMessage(string message)
    {
        int space = message.IndexOf(' ', StringComparison.Ordinal);
        if (space <= 0)
            return (null, message);

        string first = message[..space];
        bool looksLikePath = first.AsSpan().ContainsAny('.', '[') && first.AsSpan().IndexOfAnyExcept(PathCharacters) < 0
            && char.IsAsciiLetter(first[0]) && first[^1] is not ('.' or ',' or ':');
        return looksLikePath ? (first, message[(space + 1)..]) : (null, message);
    }

    /// <summary>
    /// The syntax error of <paramref name="yaml"/> as a validation error (position only: the parser message can quote
    /// content), or <c>null</c> when it parses. <paramref name="lineOffset"/> is added to the line.
    /// </summary>
    public static ConfigValidationError? SyntaxError(string yaml, int lineOffset = 0)
    {
        try
        {
            YamlText.Load(yaml);
            return null;
        }
        catch (YamlException exception)
        {
            return new ConfigValidationError(null, (int)exception.Start.Line + lineOffset, (int)exception.Start.Column, "is not valid YAML.");
        }
    }

    private static readonly System.Buffers.SearchValues<char> PathCharacters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-.[]");

    private static SyntaxNode? Root(string yaml)
    {
        YamlStream stream;
        try
        {
            stream = YamlText.Load(yaml);
        }
        catch (YamlException)
        {
            return null;
        }

        return stream.Documents.Count > 0 ? stream.Documents[0].RootNode : null;
    }

    // Returns the mark of the deepest node the path reaches; a path that leaves the tree stops at the last node found.
    private static Mark Walk(SyntaxNode node, string path, Mark best)
    {
        if (path.Length == 0)
            return best;

        switch (node)
        {
            case YamlMappingNode mapping:
                foreach ((SyntaxNode keyNode, SyntaxNode valueNode) in mapping.Children.OrderByDescending(pair => (pair.Key as YamlScalarNode)?.Value?.Length ?? 0))
                {
                    if (keyNode is not YamlScalarNode { Value: { Length: > 0 } key } || !path.StartsWith(key, StringComparison.Ordinal))
                        continue;

                    string rest = path[key.Length..];
                    if (rest.Length > 0 && rest[0] != '.' && rest[0] != '[')
                        continue;

                    return Walk(valueNode, rest.TrimStart('.'), keyNode.Start);
                }

                return best;

            case YamlSequenceNode sequence when path[0] == '[':
                int close = path.IndexOf(']', StringComparison.Ordinal);
                if (close > 1 && int.TryParse(path.AsSpan(1, close - 1), out int index) && index < sequence.Children.Count)
                {
                    SyntaxNode item = sequence.Children[index];
                    return Walk(item, path[(close + 1)..].TrimStart('.'), item.Start);
                }

                return best;

            default:
                return best;
        }
    }
}
