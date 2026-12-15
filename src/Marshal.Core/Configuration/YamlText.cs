using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Marshal.Core.Configuration;

/// <summary>
/// Loads YAML text so that every syntax error is a <see cref="YamlException"/>.
/// </summary>
public static class YamlText
{
    /// <summary>The documents of <paramref name="yaml"/>. Throws <see cref="YamlException"/> when it does not parse.</summary>
    public static YamlStream Load(string yaml)
    {
        var stream = new YamlStream();
        try
        {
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
}
