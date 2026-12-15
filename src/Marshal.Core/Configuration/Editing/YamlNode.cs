using YamlDotNet.Core;

namespace Marshal.Core.Configuration.Editing;

internal enum YamlNodeKind
{
    Scalar,
    Mapping,
    Sequence,
    Alias,
}

/// <summary>One entry of a mapping in a <see cref="YamlNode"/> tree.</summary>
internal sealed class YamlEntry(YamlNode key, YamlNode value)
{
    public YamlNode Key { get; } = key;

    public YamlNode Value { get; } = value;

    /// <summary>Index of the colon after the key; -1 when the entry has no plain <c>key:</c> form.</summary>
    public int ColonIndex { get; set; } = -1;

    /// <summary>True when the patcher cannot address this entry (merge key, complex key, no colon).</summary>
    public bool RawOnly { get; set; }
}

/// <summary>
/// A node of the YAML text with exact character ranges. <see cref="End"/> is exclusive and, for block collections,
/// the end of the last child.
/// </summary>
internal sealed class YamlNode(YamlNodeKind kind)
{
    public YamlNodeKind Kind { get; } = kind;

    public int Start { get; set; }

    public int End { get; set; }

    public bool IsFlow { get; set; }

    public ScalarStyle Style { get; set; }

    public string Text { get; set; } = string.Empty;

    public string? Anchor { get; set; }

    public string? Tag { get; set; }

    public bool RawOnly { get; set; }

    public List<YamlEntry> Entries { get; } = [];

    public List<YamlNode> Items { get; } = [];

    public YamlNode? Parent { get; set; }

    /// <summary>For a mapping value: its entry. Null for sequence items and the root.</summary>
    public YamlEntry? Entry { get; set; }

    /// <summary>For a sequence item: index of its dash (block) or -1 (flow).</summary>
    public int DashIndex { get; set; } = -1;

    public bool HasProperties => Kind == YamlNodeKind.Alias || Anchor is not null || Tag is not null;

    public bool IsScalar => Kind == YamlNodeKind.Scalar;

    public bool IsInFlow => Parent is not null && (Parent.IsFlow || Parent.IsInFlow);

    /// <summary>An empty plain scalar or <c>null</c> / <c>~</c>: a value the patcher may turn into a collection.</summary>
    public bool IsNullLike =>
        Kind == YamlNodeKind.Scalar && Style == ScalarStyle.Plain && !HasProperties
        && Text is "" or "~" or "null" or "Null" or "NULL";

    public bool IsEmptyScalar => Kind == YamlNodeKind.Scalar && Start == End;

    /// <summary>True when this node or anything below it has an anchor, alias or tag, or an entry that is raw-only.</summary>
    public bool ContainsRawOnly()
    {
        if (HasProperties || RawOnly)
            return true;

        foreach (YamlEntry entry in Entries)
        {
            if (entry.RawOnly || entry.Key.HasProperties || entry.Value.ContainsRawOnly())
                return true;
        }

        foreach (YamlNode item in Items)
        {
            if (item.ContainsRawOnly())
                return true;
        }

        return false;
    }
}
