using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>A value to write: a scalar, a sequence or a mapping, converted from plain .NET objects.</summary>
internal abstract partial record YamlValue
{
    /// <summary>Converts a .NET value; fails for types that have no YAML form.</summary>
    public static Result<YamlValue> From(object? value)
    {
        try
        {
            return Convert(value, 0);
        }
        catch (InvalidValueException ex)
        {
            return new Error(YamlPatchErrorCodes.InvalidValue, ex.Message, ErrorType.Validation);
        }
    }

    /// <summary>A mapping with one entry.</summary>
    public static YamlValue MappingOf(string key, YamlValue value) => new YamlMapping([new KeyValuePair<string, YamlValue>(key, value)]);

    /// <summary>A sequence with one item.</summary>
    public static YamlValue SequenceOf(YamlValue item) => new YamlSequence([item]);

    /// <summary>A canonical string used to compare values with parsed nodes.</summary>
    public abstract string Canonical();

    /// <summary>True for strings that a plain YAML scalar would read as another type (or as nothing).</summary>
    public static bool LooksNonString(string text) => text.Length == 0 || NonStringPattern().IsMatch(text);

    [GeneratedRegex(@"^(?:~|null|true|false|yes|no|on|off|y|n|[-+]?\.?\d.*|[-+]?\.(?:inf|nan).*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex NonStringPattern();

    private static YamlValue Convert(object? value, int depth)
    {
        if (depth > 32)
            throw new InvalidValueException("The value is nested too deeply.");

        switch (value)
        {
            case null:
                return new YamlScalar("null", Typed: true);
            case YamlValue already:
                return already;
            case string s:
                return new YamlScalar(s, Typed: false);
            case bool b:
                return new YamlScalar(b ? "true" : "false", Typed: true);
            case char c:
                return new YamlScalar(c.ToString(), Typed: false);
            case Enum e:
                return new YamlScalar(e.ToString(), Typed: false);
            case sbyte or byte or short or ushort or int or uint or long or ulong:
                return new YamlScalar(((IFormattable)value).ToString(null, CultureInfo.InvariantCulture), Typed: true);
            case double d:
                return Number(d, d.ToString("R", CultureInfo.InvariantCulture));
            case float f:
                return Number(f, f.ToString("R", CultureInfo.InvariantCulture));
            case decimal m:
                return new YamlScalar(m.ToString(CultureInfo.InvariantCulture), Typed: true);
            case JsonElement json:
                return FromJson(json, depth);
            case IDictionary dictionary:
            {
                var entries = new List<KeyValuePair<string, YamlValue>>();
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key is not string key)
                        throw new InvalidValueException("Mapping keys must be strings.");
                    entries.Add(new KeyValuePair<string, YamlValue>(key, Convert(entry.Value, depth + 1)));
                }

                return new YamlMapping(entries);
            }

            case IReadOnlyDictionary<string, object?> readOnly:
                return new YamlMapping(readOnly.Select(p => new KeyValuePair<string, YamlValue>(p.Key, Convert(p.Value, depth + 1))).ToList());
            case IEnumerable items:
                return new YamlSequence(items.Cast<object?>().Select(i => Convert(i, depth + 1)).ToList());
            default:
                throw new InvalidValueException($"A value of type {value.GetType().Name} cannot be written as YAML.");
        }
    }

    private static YamlScalar Number(double number, string text) =>
        double.IsFinite(number)
            ? new YamlScalar(text, Typed: true)
            : throw new InvalidValueException("Infinity and NaN cannot be written.");

    private static YamlValue FromJson(JsonElement json, int depth)
    {
        switch (json.ValueKind)
        {
            case JsonValueKind.Object:
                return new YamlMapping(json.EnumerateObject().Select(p => new KeyValuePair<string, YamlValue>(p.Name, FromJson(p.Value, depth + 1))).ToList());
            case JsonValueKind.Array:
                return new YamlSequence(json.EnumerateArray().Select(i => FromJson(i, depth + 1)).ToList());
            case JsonValueKind.String:
                return new YamlScalar(json.GetString()!, Typed: false);
            case JsonValueKind.Number:
                return new YamlScalar(json.GetRawText(), Typed: true);
            case JsonValueKind.True:
                return new YamlScalar("true", Typed: true);
            case JsonValueKind.False:
                return new YamlScalar("false", Typed: true);
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return new YamlScalar("null", Typed: true);
            default:
                throw new InvalidValueException("The value has no YAML form.");
        }
    }

    private sealed class InvalidValueException(string message) : Exception(message);
}

/// <summary>A string (<c>Typed</c> false) or a boolean, number or null written plain (<c>Typed</c> true).</summary>
internal sealed record YamlScalar(string Text, bool Typed) : YamlValue
{
    public override string Canonical() => Typed ? "p:" + Text : "s:" + Text;
}

internal sealed record YamlSequence(IReadOnlyList<YamlValue> Items) : YamlValue
{
    public override string Canonical() => "[" + string.Join(",", Items.Select(i => i.Canonical())) + "]";
}

internal sealed record YamlMapping(IReadOnlyList<KeyValuePair<string, YamlValue>> Entries) : YamlValue
{
    public override string Canonical() => "{" + string.Join(",", Entries.Select(e => EntryCanonical(e.Key, e.Value.Canonical()))) + "}";

    public static string EntryCanonical(string key, string valueCanonical)
    {
        var sb = new StringBuilder();
        return sb.Append(key.Length).Append(':').Append(key).Append('=').Append(valueCanonical).ToString();
    }
}
