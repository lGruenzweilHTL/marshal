namespace Marshal.Core.Configuration.Editing;

/// <summary>One step of a <see cref="YamlPath"/>: a mapping key or a sequence index.</summary>
public readonly record struct YamlPathSegment
{
    private YamlPathSegment(string? key, int index)
    {
        Key = key;
        Index = index;
    }

    /// <summary>The mapping key; null for an index segment.</summary>
    public string? Key { get; }

    /// <summary>The sequence index; meaningful for an index segment only.</summary>
    public int Index { get; }

    /// <summary>True for an index segment.</summary>
    public bool IsIndex => Key is null;

    /// <summary>A mapping key segment.</summary>
    public static YamlPathSegment ForKey(string key) => new(key ?? throw new ArgumentNullException(nameof(key)), 0);

    /// <summary>A sequence index segment.</summary>
    public static YamlPathSegment ForIndex(int index) => new(null, index);
}
