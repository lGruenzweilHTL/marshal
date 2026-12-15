using System.Text;

namespace Marshal.Core.Configuration.Editing;

/// <summary>How a line differs between two texts.</summary>
public enum LineDiffKind
{
    /// <summary>The line is in both texts.</summary>
    Equal,

    /// <summary>The line is only in the new text.</summary>
    Added,

    /// <summary>The line is only in the old text.</summary>
    Removed,
}

/// <summary>One line of a <see cref="LineDiff"/>.</summary>
/// <param name="Kind">How the line differs.</param>
/// <param name="Text">The line without its line break.</param>
public sealed record LineDiffLine(LineDiffKind Kind, string Text);

/// <summary>
/// Line diff of two texts (Myers' O(ND) algorithm), for the audit entry of a config change. Texts that differ in more than
/// <see cref="MaxEditableLines"/> lines after trimming the common start and end are reported as removed-then-added instead
/// of searching for the shortest edit.
/// </summary>
public static class LineDiff
{
    /// <summary>Size of the changed middle (old + new lines) up to which the shortest edit script is searched.</summary>
    public const int MaxEditableLines = 4000;

    /// <summary>The lines of the two texts in order, each marked equal, added or removed. A <c>null</c> text has no lines.</summary>
    public static IReadOnlyList<LineDiffLine> Compute(string? oldText, string? newText)
    {
        string[] oldLines = Split(oldText);
        string[] newLines = Split(newText);

        int start = 0;
        while (start < oldLines.Length && start < newLines.Length && oldLines[start] == newLines[start])
            start++;
        int oldEnd = oldLines.Length;
        int newEnd = newLines.Length;
        while (oldEnd > start && newEnd > start && oldLines[oldEnd - 1] == newLines[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        var result = new List<LineDiffLine>(Math.Max(oldLines.Length, newLines.Length));
        for (int i = 0; i < start; i++)
            result.Add(new LineDiffLine(LineDiffKind.Equal, oldLines[i]));

        ReadOnlySpan<string> middleOld = oldLines.AsSpan(start, oldEnd - start);
        ReadOnlySpan<string> middleNew = newLines.AsSpan(start, newEnd - start);
        if (middleOld.Length + middleNew.Length > MaxEditableLines)
        {
            foreach (string line in middleOld)
                result.Add(new LineDiffLine(LineDiffKind.Removed, line));
            foreach (string line in middleNew)
                result.Add(new LineDiffLine(LineDiffKind.Added, line));
        }
        else
        {
            result.AddRange(Myers(middleOld, middleNew));
        }

        for (int i = oldEnd; i < oldLines.Length; i++)
            result.Add(new LineDiffLine(LineDiffKind.Equal, oldLines[i]));
        return result;
    }

    /// <summary>The changed lines as <c>+ text</c> and <c>- text</c> lines (no context), cut after <paramref name="maxLines"/>.</summary>
    public static string FormatChanges(IReadOnlyList<LineDiffLine> diff, int maxLines)
    {
        var text = new StringBuilder();
        int written = 0;
        int changed = 0;
        foreach (LineDiffLine line in diff)
        {
            if (line.Kind == LineDiffKind.Equal)
                continue;
            changed++;
            if (written >= maxLines)
                continue;
            text.Append(line.Kind == LineDiffKind.Added ? "+ " : "- ").Append(line.Text).Append('\n');
            written++;
        }

        if (changed > written)
            text.Append("... ").Append(changed - written).Append(" more changed lines\n");
        return text.ToString();
    }

    private static string[] Split(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return [];
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        return lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    private static List<LineDiffLine> Myers(ReadOnlySpan<string> oldLines, ReadOnlySpan<string> newLines)
    {
        int n = oldLines.Length;
        int m = newLines.Length;
        var result = new List<LineDiffLine>(n + m);
        if (n == 0 || m == 0)
        {
            foreach (string line in oldLines)
                result.Add(new LineDiffLine(LineDiffKind.Removed, line));
            foreach (string line in newLines)
                result.Add(new LineDiffLine(LineDiffKind.Added, line));
            return result;
        }

        int max = n + m;
        int[] v = new int[(2 * max) + 3];
        int offset = max + 1;

        // trace[d] holds v (diagonals -d-1 .. d+1) as it was before round d.
        var trace = new List<int[]>();
        int found = -1;
        for (int d = 0; d <= max && found < 0; d++)
        {
            trace.Add(v.AsSpan(offset - d - 1, (2 * d) + 3).ToArray());
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])
                    ? v[offset + k + 1]
                    : v[offset + k - 1] + 1;
                int y = x - k;
                while (x < n && y < m && oldLines[x] == newLines[y])
                {
                    x++;
                    y++;
                }

                v[offset + k] = x;
                if (x >= n && y >= m)
                {
                    found = d;
                    break;
                }
            }
        }

        var reversed = new List<LineDiffLine>(n + m);
        int px = n;
        int py = m;
        for (int d = found; d >= 0; d--)
        {
            int[] snapshot = trace[d];
            int k = px - py;
            int Value(int diagonal) => snapshot[diagonal + d + 1];
            int previousK = k == -d || (k != d && Value(k - 1) < Value(k + 1)) ? k + 1 : k - 1;
            int previousX = d == 0 ? 0 : Value(previousK);
            int previousY = previousX - previousK;
            while (px > previousX && py > previousY)
            {
                px--;
                py--;
                reversed.Add(new LineDiffLine(LineDiffKind.Equal, oldLines[px]));
            }

            if (d > 0)
            {
                if (px == previousX)
                    reversed.Add(new LineDiffLine(LineDiffKind.Added, newLines[--py]));
                else
                    reversed.Add(new LineDiffLine(LineDiffKind.Removed, oldLines[--px]));
            }
        }

        reversed.Reverse();
        return reversed;
    }
}
