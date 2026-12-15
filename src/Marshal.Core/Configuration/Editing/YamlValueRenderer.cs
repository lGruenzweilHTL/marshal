using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// Renders values with YamlDotNet's emitter. Every result uses <c>\n</c> line ends, has no trailing line end and
/// is indented as if the entry or item started in column 0 (nested lines two spaces deeper).
/// </summary>
internal static class YamlValueRenderer
{
    private static readonly EmitterSettings _settings = EmitterSettings.Default
        .WithBestWidth(int.MaxValue)
        .WithNewLine("\n")
        .WithIndentedSequences();

    /// <summary>
    /// A mapping entry <c>key: value</c>. Collections are written as blocks (nested lines indented), or in flow style
    /// when <paramref name="flow"/> is set. <paramref name="preferredQuote"/> keeps the quote style of a replaced scalar.
    /// </summary>
    public static string Entry(string key, YamlValue value, bool flow, ScalarStyle? preferredQuote = null)
    {
        return Emit(e =>
        {
            e.Emit(new MappingStart(null, null, true, MappingStyle.Block));
            Key(e, key);
            Write(e, value, flow, preferredQuote);
            e.Emit(new MappingEnd());
        });
    }

    /// <summary>A block sequence item <c>- value</c>.</summary>
    public static string Item(YamlValue value, bool flow, ScalarStyle? preferredQuote = null)
    {
        return Emit(e =>
        {
            e.Emit(new SequenceStart(null, null, true, SequenceStyle.Block));
            Write(e, value, flow, preferredQuote);
            e.Emit(new SequenceEnd());
        });
    }

    /// <summary>A collection as the whole document (block style), for an empty file.</summary>
    public static string Document(YamlValue value) => Emit(e => Write(e, value, flow: false, preferredQuote: null));

    /// <summary>Adds <paramref name="spaces"/> in front of every line after the first (and the first too when asked).</summary>
    public static string Indent(string text, int spaces, bool firstLineToo = false)
    {
        if (spaces <= 0)
            return text;

        string pad = new(' ', spaces);
        string[] lines = text.Split('\n');
        for (int i = firstLineToo ? 0 : 1; i < lines.Length; i++)
        {
            if (lines[i].Length > 0)
                lines[i] = pad + lines[i];
        }

        return string.Join('\n', lines);
    }

    private static string Emit(Action<IEmitter> body)
    {
        var writer = new StringWriter();
        var emitter = new Emitter(writer, _settings);
        emitter.Emit(new StreamStart());
        emitter.Emit(new DocumentStart(null, null, true));
        body(emitter);
        emitter.Emit(new DocumentEnd(true));
        emitter.Emit(new StreamEnd());
        return writer.ToString().TrimEnd('\n');
    }

    private static void Key(IEmitter emitter, string key)
    {
        bool plainOk = !YamlValue.LooksNonString(key);
        emitter.Emit(new Scalar(null, null, key, ScalarStyle.Any, plainOk, true));
    }

    private static void Write(IEmitter emitter, YamlValue value, bool flow, ScalarStyle? preferredQuote)
    {
        switch (value)
        {
            case YamlScalar scalar:
                WriteScalar(emitter, scalar, flow, preferredQuote);
                break;
            case YamlSequence sequence:
                emitter.Emit(new SequenceStart(null, null, true, flow ? SequenceStyle.Flow : SequenceStyle.Block));
                foreach (YamlValue item in sequence.Items)
                    Write(emitter, item, flow, null);
                emitter.Emit(new SequenceEnd());
                break;
            case YamlMapping mapping:
                emitter.Emit(new MappingStart(null, null, true, flow ? MappingStyle.Flow : MappingStyle.Block));
                foreach (KeyValuePair<string, YamlValue> entry in mapping.Entries)
                {
                    Key(emitter, entry.Key);
                    Write(emitter, entry.Value, flow, null);
                }

                emitter.Emit(new MappingEnd());
                break;
            default:
                throw new InvalidOperationException("Unknown YAML value.");
        }
    }

    private static void WriteScalar(IEmitter emitter, YamlScalar scalar, bool flow, ScalarStyle? preferredQuote)
    {
        if (scalar.Typed)
        {
            emitter.Emit(new Scalar(null, null, scalar.Text, ScalarStyle.Plain, true, false));
            return;
        }

        bool multiline = scalar.Text.Contains('\n', StringComparison.Ordinal);
        ScalarStyle style = ScalarStyle.Any;
        if (multiline)
            style = flow || preferredQuote == ScalarStyle.DoubleQuoted ? ScalarStyle.DoubleQuoted : ScalarStyle.Literal;
        else if (preferredQuote is ScalarStyle.DoubleQuoted or ScalarStyle.SingleQuoted)
            style = preferredQuote.Value;

        bool plainOk = !YamlValue.LooksNonString(scalar.Text);
        emitter.Emit(new Scalar(null, null, scalar.Text, style, plainOk, true));
    }
}
