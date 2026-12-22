using Marshal.Abstractions;
using YamlDotNet.Core;

namespace Marshal.Core.Configuration.Editing;

/// <summary>Turns one operation into candidate text edits for a parsed text. Never throws for expected failures.</summary>
internal sealed partial class YamlPatchPlanner(YamlSyntaxTree tree)
{
    private readonly string _text = tree.Text;
    private readonly string _newLine = tree.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>Candidate plans in order of preference; the first one that verifies is used.</summary>
    public Result<IReadOnlyList<YamlPatchPlan>> Plan(YamlPatchOperation operation)
    {
        Result<IReadOnlyList<YamlPathSegment>> path = ParsePath(operation);
        if (path.IsFailure)
            return path.Error;

        IReadOnlyList<YamlPathSegment> segments = path.Value;
        Result<YamlValue>? value = operation switch
        {
            YamlSetOperation set => YamlValue.From(set.Value),
            YamlAppendOperation append => YamlValue.From(append.Value),
            YamlAddOperation add => YamlValue.From(add.Value),
            _ => null,
        };
        if (value is { IsFailure: true })
            return value.Error;

        return operation switch
        {
            YamlSetOperation set => PlanSet(set.Path, segments, value!.Value),
            YamlRemoveOperation remove => PlanRemove(remove.Path, segments),
            YamlRenameKeyOperation rename => PlanRename(rename.Path, segments, rename.NewKey),
            YamlAppendOperation append => PlanAppend(append.Path, segments, value!.Value),
            YamlAddOperation add => PlanAdd(add.Path, segments, add.Key, value!.Value),
            _ => new Error(YamlPatchErrorCodes.PatchFailed, "Unknown patch operation.", ErrorType.Failure),
        };
    }

    private static Result<IReadOnlyList<YamlPathSegment>> ParsePath(YamlPatchOperation operation)
    {
        if (operation.Path.Length == 0 && operation is YamlAddOperation or YamlAppendOperation)
            return Array.Empty<YamlPathSegment>();
        return YamlPath.Parse(operation.Path);
    }

    // ---- resolving ---------------------------------------------------------------------------------------------

    private sealed record Resolution(YamlNode? Node, YamlNode? MissingIn, int MissingAt);

    private static Result<Resolution> Resolve(YamlNode root, IReadOnlyList<YamlPathSegment> segments, string path)
    {
        YamlNode node = root;
        for (int i = 0; i < segments.Count; i++)
        {
            if (node.HasProperties || node.RawOnly)
                return RawOnly(path);

            YamlPathSegment segment = segments[i];
            if (segment.IsIndex)
            {
                if (node.Kind != YamlNodeKind.Sequence)
                    return node.IsNullLike ? NotFound(path) : InvalidPath(path, "is not a sequence");
                if (segment.Index >= node.Items.Count)
                    return NotFound(path);
                node = node.Items[segment.Index];
                if (node.RawOnly)
                    return RawOnly(path);
                continue;
            }

            if (node.Kind != YamlNodeKind.Mapping)
            {
                if (node.IsNullLike)
                    return new Resolution(null, node, i);
                return InvalidPath(path, "is not a mapping");
            }

            YamlEntry? entry = node.Entries.FirstOrDefault(e => e.Key.IsScalar && e.Key.Text == segment.Key);
            if (entry is null)
            {
                if (node.Entries.Any(e => e.RawOnly))
                    return RawOnly(path);
                return new Resolution(null, node, i);
            }

            if (entry.RawOnly || entry.Key.HasProperties)
                return RawOnly(path);
            node = entry.Value;
        }

        return new Resolution(node, null, 0);
    }

    private static Error RawOnly(string path) =>
        new(YamlPatchErrorCodes.RawOnly, $"'{path}' leads through an anchor, alias, tag or merge key; edit the file as text.", ErrorType.Validation);

    private static Error NotFound(string path) =>
        new(YamlPatchErrorCodes.PathNotFound, $"'{path}' does not exist.", ErrorType.NotFound);

    private static Error InvalidPath(string path, string reason) =>
        new(YamlPatchErrorCodes.InvalidPath, $"'{path}' {reason}.", ErrorType.Validation);

    private static YamlValue Nested(IEnumerable<YamlPathSegment> keys, YamlValue leaf)
    {
        YamlValue value = leaf;
        foreach (YamlPathSegment key in keys.Reverse())
            value = YamlValue.MappingOf(key.Key!, value);
        return value;
    }

    private static List<YamlPathSegment> Prefix(IReadOnlyList<YamlPathSegment> segments, int count) => segments.Take(count).ToList();

    // ---- operations --------------------------------------------------------------------------------------------

    private Result<IReadOnlyList<YamlPatchPlan>> PlanSet(string path, IReadOnlyList<YamlPathSegment> segments, YamlValue value) =>
        PlanValueAt(path, segments, value);

    private Result<IReadOnlyList<YamlPatchPlan>> PlanAppend(string path, IReadOnlyList<YamlPathSegment> segments, YamlValue value)
    {
        Result<Resolution> resolved = Resolve(tree.Root, segments, path);
        if (resolved.IsFailure)
            return resolved.Error;

        YamlNode? node = resolved.Value.Node;
        if (node is { Kind: YamlNodeKind.Sequence })
        {
            if (node.HasProperties || node.RawOnly)
                return RawOnly(path);
            return AppendItem(node, segments, value);
        }

        if (node is { Kind: YamlNodeKind.Mapping } or { IsNullLike: false })
            return node is { HasProperties: true } ? RawOnly(path) : InvalidPath(path, "is not a sequence");

        return PlanValueAt(path, segments, YamlValue.SequenceOf(value));
    }

    private Result<IReadOnlyList<YamlPatchPlan>> PlanAdd(string path, IReadOnlyList<YamlPathSegment> segments, string key, YamlValue value)
    {
        Result<Resolution> resolved = Resolve(tree.Root, segments, path);
        if (resolved.IsFailure)
            return resolved.Error;

        YamlNode? node = resolved.Value.Node;
        if (node is { Kind: YamlNodeKind.Mapping })
        {
            if (node.HasProperties || node.RawOnly)
                return RawOnly(path);
            if (node.Entries.Any(e => e.RawOnly))
                return RawOnly(path);
            return AddEntry(node, segments, key, value, path);
        }

        if (node is { IsNullLike: false })
            return node.HasProperties ? RawOnly(path) : InvalidPath(path, "is not a mapping");

        return PlanValueAt(path, segments, YamlValue.MappingOf(key, value));
    }

    /// <summary>Sets the value at the path; a missing path is created as mappings.</summary>
    private Result<IReadOnlyList<YamlPatchPlan>> PlanValueAt(string path, IReadOnlyList<YamlPathSegment> segments, YamlValue value)
    {
        Result<Resolution> resolved = Resolve(tree.Root, segments, path);
        if (resolved.IsFailure)
            return resolved.Error;

        if (resolved.Value.Node is { } node)
        {
            if (node.ContainsRawOnly())
                return RawOnly(path);
            Result<IReadOnlyList<IReadOnlyList<YamlTextEdit>>> candidates = ReplaceValue(node, value, path);
            if (candidates.IsFailure)
                return candidates.Error;
            return candidates.Value.Select(edits => new YamlPatchPlan(edits, segments, value.Canonical(), null)).ToList();
        }

        YamlNode container = resolved.Value.MissingIn!;
        int at = resolved.Value.MissingAt;
        var rest = segments.Skip(at).ToList();
        if (rest.Any(s => s.IsIndex))
            return NotFound(path);

        YamlValue nested = Nested(rest, value);
        IReadOnlyList<YamlPathSegment> containerPath = Prefix(segments, at);
        if (container.Kind == YamlNodeKind.Mapping)
        {
            if (container.HasProperties || container.RawOnly)
                return RawOnly(path);
            return AddEntry(container, containerPath, rest[0].Key!, Nested(rest.Skip(1), value), path);
        }

        Result<IReadOnlyList<IReadOnlyList<YamlTextEdit>>> replaced = ReplaceValue(container, nested, YamlPath.Format(containerPath));
        if (replaced.IsFailure)
            return replaced.Error;
        return replaced.Value.Select(edits => new YamlPatchPlan(edits, containerPath, nested.Canonical(), null)).ToList();
    }

    // ---- add and append ----------------------------------------------------------------------------------------

    private Result<IReadOnlyList<YamlPatchPlan>> AddEntry(
        YamlNode mapping, IReadOnlyList<YamlPathSegment> containerPath, string key, YamlValue value, string path)
    {
        if (mapping.Entries.Any(e => e.Key.IsScalar && e.Key.Text == key))
            return new Error(YamlPatchErrorCodes.PathExists, $"'{path}' already has the key '{key}'.", ErrorType.Conflict);

        List<string> expected = [.. YamlCanonical.ChildrenOf(mapping)!, YamlMapping.EntryCanonical(key, value.Canonical())];
        YamlTextEdit edit;
        if (mapping.IsFlow)
        {
            string entry = YamlValueRenderer.Entry(key, value, flow: true);
            edit = mapping.Entries.Count == 0
                ? new YamlTextEdit(mapping.Start + 1, mapping.Start + 1, Nl(entry))
                : new YamlTextEdit(mapping.Entries[^1].Value.End, mapping.Entries[^1].Value.End, ", " + Nl(entry));
        }
        else
        {
            int column = tree.Column(mapping.Entries[0].Key.Start);
            string entry = YamlValueRenderer.Indent(YamlValueRenderer.Entry(key, value, flow: false), column, firstLineToo: true);
            edit = InsertAfterLine(mapping.Entries[^1].Value.End, entry);
        }

        return Single(new YamlPatchPlan([edit], containerPath, null, expected));
    }

    private Result<IReadOnlyList<YamlPatchPlan>> AppendItem(YamlNode sequence, IReadOnlyList<YamlPathSegment> containerPath, YamlValue value)
    {
        List<string> expected = [.. YamlCanonical.ChildrenOf(sequence)!, value.Canonical()];
        YamlTextEdit edit;
        if (sequence.IsFlow)
        {
            string item = FlowText(value);
            edit = sequence.Items.Count == 0
                ? new YamlTextEdit(sequence.Start + 1, sequence.Start + 1, item)
                : new YamlTextEdit(sequence.Items[^1].End, sequence.Items[^1].End, ", " + item);
        }
        else
        {
            YamlNode first = sequence.Items[0];
            if (first.DashIndex < 0)
                return RawOnly(YamlPath.Format(containerPath));
            string item = YamlValueRenderer.Indent(YamlValueRenderer.Item(value, flow: false), tree.Column(first.DashIndex), firstLineToo: true);
            edit = InsertAfterLine(sequence.Items[^1].End, item);
        }

        return Single(new YamlPatchPlan([edit], containerPath, null, expected));
    }

    private YamlTextEdit InsertAfterLine(int contentEnd, string lines)
    {
        int lineFeed = tree.LineFeedAtOrAfter(contentEnd);
        return lineFeed < _text.Length
            ? new YamlTextEdit(lineFeed + 1, lineFeed + 1, Nl(lines) + _newLine)
            : new YamlTextEdit(_text.Length, _text.Length, _newLine + Nl(lines) + _newLine);
    }

    // ---- remove ------------------------------------------------------------------------------------------------

    private Result<IReadOnlyList<YamlPatchPlan>> PlanRemove(string path, IReadOnlyList<YamlPathSegment> segments)
    {
        Result<Resolution> resolved = Resolve(tree.Root, segments, path);
        if (resolved.IsFailure)
            return resolved.Error;

        YamlNode? node = resolved.Value.Node;
        if (node is null)
            return NotFound(path);
        if (node.ContainsRawOnly() || node.IsInFlow || node.Parent is null)
            return RawOnly(path);

        YamlNode parent = node.Parent;
        IReadOnlyList<YamlPathSegment> containerPath = Prefix(segments, segments.Count - 1);
        List<string> expected = [.. YamlCanonical.ChildrenOf(parent)!];
        YamlTextEdit edit;
        if (parent.Kind == YamlNodeKind.Mapping)
        {
            YamlEntry entry = node.Entry!;
            int index = parent.Entries.IndexOf(entry);
            expected.RemoveAt(index);
            int keyStart = entry.Key.Start;
            string before = _text[tree.LineStart(keyStart)..keyStart];
            if (before.Trim().Length == 0)
            {
                edit = DeleteLines(keyStart, node.End);
            }
            else if (before.Trim() == "-" && index + 1 < parent.Entries.Count && parent.Entries[0] == entry)
            {
                edit = new YamlTextEdit(keyStart, parent.Entries[index + 1].Key.Start, string.Empty);
            }
            else
            {
                return RawOnly(path);
            }
        }
        else
        {
            int index = parent.Items.IndexOf(node);
            expected.RemoveAt(index);
            if (node.DashIndex < 0)
                return RawOnly(path);
            string before = _text[tree.LineStart(node.DashIndex)..node.DashIndex];
            if (before.Trim().Length != 0)
                return RawOnly(path);
            edit = DeleteLines(node.DashIndex, node.End);
        }

        return Single(new YamlPatchPlan([edit], containerPath, null, expected));
    }

    private Result<IReadOnlyList<YamlPatchPlan>> PlanRename(string path, IReadOnlyList<YamlPathSegment> segments, string newKey)
    {
        if (segments[^1].IsIndex || !SafeKey().IsMatch(newKey))
            return InvalidPath(path, "cannot be renamed to this key (only a mapping key to letters, digits, '_' and '-')");

        Result<Resolution> resolved = Resolve(tree.Root, segments, path);
        if (resolved.IsFailure)
            return resolved.Error;

        YamlNode? node = resolved.Value.Node;
        if (node is null)
            return NotFound(path);
        if (node.ContainsRawOnly() || node.Parent is not { Kind: YamlNodeKind.Mapping } parent || node.Entry is not { } entry)
            return RawOnly(path);
        if (parent.Entries.Any(other => other != entry && other.Key.IsScalar && other.Key.Text == newKey))
            return InvalidPath(path, $"cannot be renamed to '{newKey}': the key exists");

        List<string> expected = [.. YamlCanonical.ChildrenOf(parent)!];
        expected[parent.Entries.IndexOf(entry)] = YamlMapping.EntryCanonical(newKey, YamlCanonical.Of(node));
        return Single(new YamlPatchPlan([new YamlTextEdit(entry.Key.Start, entry.Key.End, newKey)], Prefix(segments, segments.Count - 1), null, expected));
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[A-Za-z_][A-Za-z0-9_-]*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex SafeKey();

    private YamlTextEdit DeleteLines(int firstIndex, int contentEnd)
    {
        int lineFeed = tree.LineFeedAtOrAfter(contentEnd);
        return new YamlTextEdit(tree.LineStart(firstIndex), Math.Min(lineFeed + 1, _text.Length), string.Empty);
    }

    // ---- replacing a value -------------------------------------------------------------------------------------

    private Result<IReadOnlyList<IReadOnlyList<YamlTextEdit>>> ReplaceValue(YamlNode node, YamlValue value, string path)
    {
        if (node.Parent is null)
            return ReplaceRoot(node, value, path);

        var candidates = new List<IReadOnlyList<YamlTextEdit>>();
        if (BlockScalarContent(node, value) is { } contentOnly)
            candidates.Add(contentOnly);

        bool inFlow = node.IsInFlow;
        bool flow = inFlow || node.IsFlow && value is not YamlScalar;
        ScalarStyle? quote = node.IsScalar && node.Style is ScalarStyle.DoubleQuoted or ScalarStyle.SingleQuoted ? node.Style : null;
        if (inFlow)
        {
            string text = FlowText(value, quote);
            candidates.Add([new YamlTextEdit(node.Start, node.End, node.IsEmptyScalar ? " " + text : text)]);
        }
        else if (node.Parent.Kind == YamlNodeKind.Mapping)
        {
            candidates.Add(ReplaceMappingValue(node, value, flow, quote));
        }
        else
        {
            candidates.Add(ReplaceSequenceItem(node, value, flow, quote));
        }

        return candidates;
    }

    private List<YamlTextEdit> ReplaceMappingValue(YamlNode node, YamlValue value, bool flow, ScalarStyle? quote)
    {
        YamlEntry entry = node.Entry!;
        int keyColumn = tree.Column(entry.Key.Start);
        int colon = entry.ColonIndex;
        bool sameLine = !_text.AsSpan(colon + 1, Math.Max(0, node.Start - colon - 1)).Contains('\n');
        string rendered = YamlValueRenderer.Entry("k", value, flow, quote)[2..];

        if (rendered[0] == '\n')
        {
            string lines = rendered[1..];
            if (sameLine)
            {
                string? comment = TrailingComment(node.End);
                int end = comment is null ? node.End : tree.LineFeedAtOrAfter(node.End);
                string text = (comment is null ? string.Empty : " " + comment) + "\n" + YamlValueRenderer.Indent(lines, keyColumn, firstLineToo: true);
                return [new YamlTextEdit(colon + 1, end, Nl(text))];
            }

            int oldColumn = tree.Column(node.Start);
            string indented = Reindent(lines, oldColumn - 2);
            return [new YamlTextEdit(tree.LineStart(node.Start), node.End, Nl(indented))];
        }

        string body = rendered[1..];
        int firstBreak = body.IndexOf('\n', StringComparison.Ordinal);
        if (firstBreak < 0)
        {
            string text = body + HeaderComment(node);
            if (sameLine)
                return [new YamlTextEdit(node.Start, node.End, node.IsEmptyScalar ? " " + text : text)];
            return [new YamlTextEdit(colon + 1, node.End, " " + text)];
        }

        string? trailing = TrailingComment(node.End);
        string head = body[..firstBreak] + (trailing is null ? string.Empty : " " + trailing);
        string rest = YamlValueRenderer.Indent(body[(firstBreak + 1)..], keyColumn, firstLineToo: true);
        int stop = trailing is null ? node.End : tree.LineFeedAtOrAfter(node.End);
        return [new YamlTextEdit(colon + 1, stop, Nl(" " + head + "\n" + rest))];
    }

    private List<YamlTextEdit> ReplaceSequenceItem(YamlNode node, YamlValue value, bool flow, ScalarStyle? quote)
    {
        int dash = node.DashIndex;
        if (dash < 0)
            return [];

        int dashColumn = tree.Column(dash);
        bool sameLine = !_text.AsSpan(dash + 1, Math.Max(0, node.Start - dash - 1)).Contains('\n');
        string body = YamlValueRenderer.Item(value, flow, quote)[2..];
        int firstBreak = body.IndexOf('\n', StringComparison.Ordinal);
        if (firstBreak < 0)
        {
            string text = body + HeaderComment(node);
            if (sameLine)
                return [new YamlTextEdit(node.Start, node.End, node.IsEmptyScalar ? " " + text : text)];
            return [new YamlTextEdit(dash + 1, node.End, " " + text)];
        }

        string? trailing = TrailingComment(node.End);
        string head = body[..firstBreak] + (trailing is null ? string.Empty : " " + trailing);
        string rest = YamlValueRenderer.Indent(body[(firstBreak + 1)..], dashColumn, firstLineToo: true);
        int stop = trailing is null ? node.End : tree.LineFeedAtOrAfter(node.End);
        return [new YamlTextEdit(dash + 1, stop, Nl(" " + head + "\n" + rest))];
    }

    /// <summary>Keeps the header (<c>|</c>, <c>|-</c>, comment) of a block scalar and replaces only its lines.</summary>
    private List<YamlTextEdit>? BlockScalarContent(YamlNode node, YamlValue value)
    {
        if (!node.IsScalar || node.Style is not (ScalarStyle.Literal or ScalarStyle.Folded) || node.IsInFlow
            || value is not YamlScalar { Typed: false } scalar)
        {
            return null;
        }

        int headerEnd = _text.IndexOf('\n', node.Start);
        if (headerEnd < 0)
            return null;

        int indent = -1;
        for (int line = headerEnd + 1; line < _text.Length;)
        {
            int lineEnd = tree.LineFeedAtOrAfter(line);
            string content = _text[line..lineEnd].TrimEnd('\r');
            if (content.Trim().Length > 0)
            {
                indent = content.Length - content.TrimStart(' ').Length;
                break;
            }

            line = lineEnd + 1;
        }

        if (indent <= 0)
        {
            YamlEntry? entry = node.Entry;
            int parentColumn = entry is not null ? tree.Column(entry.Key.Start) : node.DashIndex >= 0 ? tree.Column(node.DashIndex) : 0;
            indent = parentColumn + 2;
        }

        string pad = new(' ', indent);
        string body = string.Join('\n', scalar.Text.TrimEnd('\n').Split('\n').Select(l => l.Length == 0 ? l : pad + l));
        bool hadContent = node.End > headerEnd;
        return hadContent
            ? [new YamlTextEdit(headerEnd + 1, node.End, Nl(body))]
            : [new YamlTextEdit(headerEnd + 1, headerEnd + 1, Nl(body) + _newLine)];
    }

    private Result<IReadOnlyList<IReadOnlyList<YamlTextEdit>>> ReplaceRoot(YamlNode root, YamlValue value, string path)
    {
        if (!root.IsNullLike || root.Text.Length > 0 || value is YamlScalar)
            return RawOnly(path);

        string document = YamlValueRenderer.Document(value);
        string prefix = _text.Length > 0 && !_text.EndsWith('\n') ? _newLine : string.Empty;
        return new List<IReadOnlyList<YamlTextEdit>> { new[] { new YamlTextEdit(_text.Length, _text.Length, prefix + Nl(document) + _newLine) } };
    }

    // ---- small helpers -----------------------------------------------------------------------------------------

    private string Nl(string text) => _newLine == "\n" ? text : text.Replace("\n", _newLine, StringComparison.Ordinal);

    private string FlowText(YamlValue value, ScalarStyle? quote = null) => YamlValueRenderer.Entry("k", value, flow: true, quote)[2..].TrimStart();

    private static Result<IReadOnlyList<YamlPatchPlan>> Single(YamlPatchPlan plan) => new List<YamlPatchPlan> { plan };

    /// <summary>The <c>#</c> comment between <paramref name="end"/> and the end of its line, or null.</summary>
    private string? TrailingComment(int end)
    {
        string tail = _text[end..tree.LineFeedAtOrAfter(end)].Trim();
        return tail.StartsWith('#') ? tail : null;
    }

    /// <summary>The comment on the header line of a block scalar, with the spacing used to put it behind an inline value.</summary>
    private string HeaderComment(YamlNode node)
    {
        if (!node.IsScalar || node.Style is not (ScalarStyle.Literal or ScalarStyle.Folded))
            return string.Empty;

        int headerEnd = tree.LineFeedAtOrAfter(node.Start);
        string header = _text[node.Start..headerEnd].Trim();
        int hash = header.IndexOf('#', StringComparison.Ordinal);
        return hash > 0 && header[..hash].Trim().Length <= 4 ? "  " + header[hash..] : string.Empty;
    }

    private static string Reindent(string lines, int delta)
    {
        if (delta >= 0)
            return YamlValueRenderer.Indent(lines, delta, firstLineToo: true);

        int remove = -delta;
        return string.Join('\n', lines.Split('\n').Select(l => l.Length >= remove && l[..remove].Trim().Length == 0 ? l[remove..] : l));
    }
}
