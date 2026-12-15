using Marshal.Abstractions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Marshal.Core.Configuration.Editing;

/// <summary>The parsed text with character ranges of every node (first document only).</summary>
internal sealed class YamlSyntaxTree
{
    private YamlSyntaxTree(string text, YamlNode root)
    {
        Text = text;
        Root = root;
    }

    public string Text { get; }

    /// <summary>The root node. An empty document has an empty scalar at the end of the text.</summary>
    public YamlNode Root { get; }

    public static Result<YamlSyntaxTree> Parse(string text)
    {
        try
        {
            return new Builder(text).Build();
        }
        catch (YamlException ex)
        {
            return NotValid(ex);
        }
        catch (InvalidOperationException ex)
        {
            return NotValid(YamlText.SyntaxError(text, ex));
        }
    }

    private static Error NotValid(YamlException ex) => new(
        YamlPatchErrorCodes.InvalidYaml,
        $"The YAML is not valid (line {ex.Start.Line}, column {ex.Start.Column}).",
        ErrorType.Validation);

    /// <summary>Index of the first character of the line that contains <paramref name="index"/>.</summary>
    public int LineStart(int index) => index <= 0 ? 0 : Text.LastIndexOf('\n', index - 1) + 1;

    /// <summary>Index of the line feed that ends the line containing <paramref name="index"/>; the text length when there is none.</summary>
    public int LineFeedAtOrAfter(int index)
    {
        int lf = Text.IndexOf('\n', Math.Min(index, Text.Length));
        return lf < 0 ? Text.Length : lf;
    }

    public int Column(int index) => index - LineStart(index);

    private sealed class Builder(string text)
    {
        private readonly Parser _parser = new(new StringReader(text));

        public Result<YamlSyntaxTree> Build()
        {
            Next(); // stream start
            Next(); // document start or stream end
            if (_parser.Current is not DocumentStart)
                return new YamlSyntaxTree(text, new YamlNode(YamlNodeKind.Scalar) { Start = text.Length, End = text.Length, Style = ScalarStyle.Plain });

            Next();
            YamlNode root = ReadNode(null);
            Next(); // past the document end: next document or stream end
            if (_parser.Current is not StreamEnd)
                return new Error(YamlPatchErrorCodes.RawOnly, "The file has more than one YAML document.", ErrorType.Validation);

            return new YamlSyntaxTree(text, root);
        }

        private void Next()
        {
            if (!_parser.MoveNext())
                throw new InvalidOperationException("Unexpected end of YAML events.");
        }

        private YamlNode ReadNode(YamlNode? parent)
        {
            ParsingEvent e = _parser.Current!;
            switch (e)
            {
                case Scalar scalar:
                {
                    Next();
                    var node = new YamlNode(YamlNodeKind.Scalar)
                    {
                        Start = (int)scalar.Start.Index,
                        End = (int)scalar.End.Index,
                        Style = scalar.Style,
                        Text = scalar.Value,
                        Anchor = scalar.Anchor.IsEmpty ? null : scalar.Anchor.Value,
                        Tag = scalar.Tag.IsEmpty ? null : scalar.Tag.Value,
                        Parent = parent,
                    };
                    if (scalar.Style is ScalarStyle.Literal or ScalarStyle.Folded)
                        node.End = TrimBlockScalarEnd(node.Start, node.End);
                    return node;
                }

                case AnchorAlias alias:
                    Next();
                    return new YamlNode(YamlNodeKind.Alias)
                    {
                        Start = (int)alias.Start.Index,
                        End = (int)alias.End.Index,
                        Text = alias.Value.Value,
                        Parent = parent,
                    };

                case MappingStart mapping:
                    return ReadMapping(mapping, parent);

                case SequenceStart sequence:
                    return ReadSequence(sequence, parent);

                default:
                    throw new InvalidOperationException($"Unexpected YAML event {e.GetType().Name}.");
            }
        }

        private YamlNode ReadMapping(MappingStart start, YamlNode? parent)
        {
            Next();
            var node = new YamlNode(YamlNodeKind.Mapping)
            {
                Start = (int)start.Start.Index,
                IsFlow = start.Style == MappingStyle.Flow,
                Anchor = start.Anchor.IsEmpty ? null : start.Anchor.Value,
                Tag = start.Tag.IsEmpty ? null : start.Tag.Value,
                Parent = parent,
            };
            while (_parser.Current is not MappingEnd)
            {
                YamlNode key = ReadNode(node);
                YamlNode value = ReadNode(node);
                var entry = new YamlEntry(key, value);
                key.Entry = entry;
                value.Entry = entry;
                node.Entries.Add(entry);
                PrepareEntry(entry);
            }

            if (node.IsFlow)
            {
                node.End = (int)_parser.Current!.Start.Index + 1;
                if (node.Start >= text.Length || text[node.Start] != '{' || node.End > text.Length || text[node.End - 1] != '}')
                    node.RawOnly = true;
            }
            else
            {
                node.End = node.Entries.Count == 0 ? node.Start : node.Entries[^1].Value.End;
            }

            Next();
            return node;
        }

        private YamlNode ReadSequence(SequenceStart start, YamlNode? parent)
        {
            Next();
            var node = new YamlNode(YamlNodeKind.Sequence)
            {
                Start = (int)start.Start.Index,
                IsFlow = start.Style == SequenceStyle.Flow,
                Anchor = start.Anchor.IsEmpty ? null : start.Anchor.Value,
                Tag = start.Tag.IsEmpty ? null : start.Tag.Value,
                Parent = parent,
            };
            while (_parser.Current is not SequenceEnd)
            {
                YamlNode item = ReadNode(node);
                node.Items.Add(item);
                if (!node.IsFlow)
                    PrepareItem(item);
            }

            if (node.IsFlow)
            {
                node.End = (int)_parser.Current!.Start.Index + 1;
                if (node.Start >= text.Length || text[node.Start] != '[' || node.End > text.Length || text[node.End - 1] != ']')
                    node.RawOnly = true;
            }
            else
            {
                node.End = node.Items.Count == 0 ? node.Start : node.Items[^1].End;
            }

            Next();
            return node;
        }

        private void PrepareEntry(YamlEntry entry)
        {
            YamlNode key = entry.Key;
            if (key.Kind != YamlNodeKind.Scalar)
            {
                entry.RawOnly = true;
                return;
            }

            if (key.Style == ScalarStyle.Plain && key.Text == "<<")
                entry.RawOnly = true;

            int i = key.End;
            while (i < text.Length && text[i] is ' ' or '\t')
                i++;
            if (i >= text.Length || text[i] != ':')
            {
                entry.RawOnly = true;
                return;
            }

            entry.ColonIndex = i;
            if (entry.Value.IsScalar && entry.Value.Style == ScalarStyle.Plain && entry.Value.Start == entry.Value.End)
            {
                entry.Value.Start = i + 1;
                entry.Value.End = i + 1;
            }
        }

        private void PrepareItem(YamlNode item)
        {
            int i = item.Start - 1;
            while (i >= 0 && text[i] is ' ' or '\t' or '\n' or '\r')
                i--;
            if (i >= 0 && text[i] == '-')
            {
                item.DashIndex = i;
                if (item.IsScalar && item.Style == ScalarStyle.Plain && item.Start == item.End)
                {
                    item.Start = i + 1;
                    item.End = i + 1;
                }
            }
            else
            {
                item.RawOnly = true;
            }
        }

        private int TrimBlockScalarEnd(int start, int end)
        {
            end = Math.Min(end, text.Length);
            while (end > start && text[end - 1] is '\n' or '\r' or ' ' or '\t')
                end--;
            return end;
        }
    }
}
