using System.Text;
using YamlDotNet.Core;

namespace Marshal.Core.Configuration.Editing;

/// <summary>Canonical strings of parsed nodes, used to prove that a patch changed only what it should.</summary>
internal static class YamlCanonical
{
    /// <summary>The canonical string of <paramref name="node"/>; the node at <paramref name="skip"/> is written as <c>?</c>.</summary>
    public static string Of(YamlNode node, IReadOnlyList<YamlPathSegment>? skip = null) => Of(node, skip, 0);

    /// <summary>Canonical strings of the children of a collection (<c>key=value</c> for mappings); null for other nodes.</summary>
    public static IReadOnlyList<string>? ChildrenOf(YamlNode node)
    {
        if (node.IsNullLike)
            return [];
        return node.Kind switch
        {
            YamlNodeKind.Mapping => node.Entries.Select(e => YamlMapping.EntryCanonical(e.Key.Text, Of(e.Value, null, 0))).ToList(),
            YamlNodeKind.Sequence => node.Items.Select(i => Of(i, null, 0)).ToList(),
            _ => null,
        };
    }

    /// <summary>Finds the node at <paramref name="path"/>; null when it does not exist.</summary>
    public static YamlNode? Find(YamlNode root, IReadOnlyList<YamlPathSegment> path)
    {
        YamlNode? node = root;
        foreach (YamlPathSegment segment in path)
        {
            if (node is null)
                return null;
            node = segment.IsIndex
                ? node.Kind == YamlNodeKind.Sequence && segment.Index < node.Items.Count ? node.Items[segment.Index] : null
                : node.Kind == YamlNodeKind.Mapping ? node.Entries.FirstOrDefault(e => e.Key.Text == segment.Key)?.Value : null;
        }

        return node;
    }

    private static string Of(YamlNode node, IReadOnlyList<YamlPathSegment>? skip, int depth)
    {
        if (skip is not null && depth == skip.Count)
            return "?";

        var sb = new StringBuilder();
        if (node.Anchor is not null)
            sb.Append('&').Append(node.Anchor);
        if (node.Tag is not null)
            sb.Append('!').Append(node.Tag);

        switch (node.Kind)
        {
            case YamlNodeKind.Alias:
                return sb.Append('*').Append(node.Text).ToString();
            case YamlNodeKind.Scalar:
                return sb.Append(Scalar(node)).ToString();
            case YamlNodeKind.Sequence:
                sb.Append('[');
                for (int i = 0; i < node.Items.Count; i++)
                {
                    bool onPath = skip is not null && depth < skip.Count && skip[depth].IsIndex && skip[depth].Index == i;
                    sb.Append(i == 0 ? string.Empty : ",").Append(Of(node.Items[i], onPath ? skip : null, onPath ? depth + 1 : 0));
                }

                return sb.Append(']').ToString();
            default:
                sb.Append('{');
                for (int i = 0; i < node.Entries.Count; i++)
                {
                    YamlEntry entry = node.Entries[i];
                    bool onPath = skip is not null && depth < skip.Count && !skip[depth].IsIndex && skip[depth].Key == entry.Key.Text;
                    sb.Append(i == 0 ? string.Empty : ",")
                        .Append(YamlMapping.EntryCanonical(entry.Key.Text, Of(entry.Value, onPath ? skip : null, onPath ? depth + 1 : 0)));
                }

                return sb.Append('}').ToString();
        }
    }

    private static string Scalar(YamlNode node)
    {
        if (node.Style != ScalarStyle.Plain)
            return "s:" + node.Text;
        if (node.Text is "" or "~" or "null" or "Null" or "NULL")
            return "p:null";
        return (YamlValue.LooksNonString(node.Text) ? "p:" : "s:") + node.Text;
    }
}
