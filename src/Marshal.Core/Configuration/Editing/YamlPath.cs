using System.Globalization;
using System.Text;
using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// Paths into a YAML document: keys separated by dots, indexes in brackets (<c>rules[2].tier</c>). A key that contains
/// <c>.</c>, <c>[</c> or <c>\</c> is written with a backslash in front of it (<c>satellites.assist_satellite\.kitchen.verbosity</c>);
/// <see cref="Escape"/> does that.
/// </summary>
public static class YamlPath
{
    /// <summary>Splits <paramref name="path"/> into segments. A path has at least one segment.</summary>
    public static Result<IReadOnlyList<YamlPathSegment>> Parse(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var segments = new List<YamlPathSegment>();
        var key = new StringBuilder();
        bool keyStarted = false;
        bool afterIndex = false;
        int i = 0;
        while (i < path.Length)
        {
            char c = path[i];
            switch (c)
            {
                case '\\' when i + 1 < path.Length:
                    key.Append(path[i + 1]);
                    keyStarted = true;
                    i += 2;
                    break;
                case '.':
                    if (!keyStarted && !afterIndex)
                        return Invalid(path);
                    if (keyStarted)
                        segments.Add(YamlPathSegment.ForKey(key.ToString()));
                    key.Clear();
                    keyStarted = false;
                    afterIndex = false;
                    i++;
                    if (i == path.Length)
                        return Invalid(path);
                    break;
                case '[':
                    if (keyStarted)
                    {
                        segments.Add(YamlPathSegment.ForKey(key.ToString()));
                        key.Clear();
                        keyStarted = false;
                    }

                    int close = path.IndexOf(']', i);
                    if (close < 0 || !int.TryParse(path.AsSpan(i + 1, close - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                        return Invalid(path);
                    segments.Add(YamlPathSegment.ForIndex(index));
                    afterIndex = true;
                    i = close + 1;
                    if (i < path.Length && path[i] != '.' && path[i] != '[')
                        return Invalid(path);
                    break;
                default:
                    if (afterIndex)
                        return Invalid(path);
                    key.Append(c);
                    keyStarted = true;
                    i++;
                    break;
            }
        }

        if (keyStarted)
            segments.Add(YamlPathSegment.ForKey(key.ToString()));
        return segments.Count == 0 ? Invalid(path) : segments;
    }

    /// <summary>Escapes a single key for use inside a path.</summary>
    public static string Escape(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(".", "\\.", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);
    }

    /// <summary>Writes segments as a path.</summary>
    public static string Format(IEnumerable<YamlPathSegment> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        var sb = new StringBuilder();
        foreach (YamlPathSegment segment in segments)
        {
            if (segment.IsIndex)
            {
                sb.Append('[').Append(segment.Index.ToString(CultureInfo.InvariantCulture)).Append(']');
                continue;
            }

            if (sb.Length > 0)
                sb.Append('.');
            sb.Append(Escape(segment.Key!));
        }

        return sb.ToString();
    }

    private static Error InvalidError(string path) =>
        new(YamlPatchErrorCodes.InvalidPath, $"'{path}' is not a valid path.", ErrorType.Validation);

    private static Result<IReadOnlyList<YamlPathSegment>> Invalid(string path) =>
        Result.Failure<IReadOnlyList<YamlPathSegment>>(InvalidError(path));
}
