using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Marshal.Core.Configuration;

/// <summary>
/// Loads YAML text so that every syntax error is a <see cref="YamlException"/>.
/// </summary>
public static class YamlText
{
    private const int MaxDepth = 100;

    /// <summary>The documents of <paramref name="yaml"/>. Throws <see cref="YamlException"/> when it does not parse.</summary>
    public static YamlStream Load(string yaml)
    {
        var stream = new YamlStream();
        try
        {
            CheckDepth(yaml);
            stream.Load(new StringReader(yaml));
            return stream;
        }
        catch (InvalidOperationException exception)
        {
            throw SyntaxError(yaml, exception);
        }
    }

    /// <summary>
    /// YamlDotNet's scanner throws <see cref="InvalidOperationException"/> without a position for some malformed text (an
    /// unclosed <c>[</c> followed by a mapping entry). This is that error at the end of the last part that was read.
    /// </summary>
    public static YamlException SyntaxError(string yaml, InvalidOperationException exception)
    {
        var parser = new Parser(new StringReader(yaml));
        Mark last = Mark.Empty;
        try
        {
            while (parser.MoveNext())
                last = parser.Current?.End ?? last;
        }
        catch (Exception error) when (error is InvalidOperationException or YamlException)
        {
            // Only the position of the last event before the error is of interest.
        }

        return new YamlException(last, last, "The text is not valid YAML.", exception);
    }

    // YamlStream builds nodes recursively: deeply nested text would overflow the stack and end the process.
    private static void CheckDepth(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        int depth = 0;
        while (parser.MoveNext())
        {
            ParsingEvent current = parser.Current!;
            depth += current switch
            {
                MappingStart or SequenceStart => 1,
                MappingEnd or SequenceEnd => -1,
                _ => 0,
            };
            if (depth > MaxDepth)
                throw new YamlException(current.Start, current.End, $"The text is nested more than {MaxDepth} levels deep.");
        }
    }
}
