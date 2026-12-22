using System.Collections;
using System.Globalization;
using System.Text.Json;
using YamlDotNet.RepresentationModel;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Values of YAML nodes and of patch operations in one comparable form, so the setup can tell whether a key already holds what it
/// would write: scalars are text (<c>true</c>, <c>8443</c>), sequences are lists, mappings are dictionaries.
/// </summary>
internal static class ConfigValues
{
    public static object? FromNode(YamlNode node) => node switch
    {
        YamlScalarNode scalar => scalar.Value,
        YamlSequenceNode sequence => sequence.Children.Select(FromNode).ToList(),
        YamlMappingNode mapping => mapping.Children.Where(pair => pair.Key is YamlScalarNode).ToDictionary(pair => ((YamlScalarNode)pair.Key).Value ?? "", pair => FromNode(pair.Value), StringComparer.Ordinal),
        _ => null,
    };

    /// <summary>The value of a patch operation in the same form as <see cref="FromNode"/>.</summary>
    public static object? Plain(object? value) => value switch
    {
        null => null,
        string text => text,
        bool flag => flag ? "true" : "false",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        JsonElement element => element.ToString(),
        IDictionary dictionary => dictionary.Keys.Cast<object>().ToDictionary(key => key.ToString() ?? "", key => Plain(dictionary[key]), StringComparer.Ordinal),
        IEnumerable items => items.Cast<object?>().Select(Plain).ToList(),
        _ => value.ToString(),
    };

    /// <summary>True when both hold the same (mappings regardless of the order of their keys).</summary>
    public static bool Same(object? left, object? right) => Canonical(Plain(left)) == Canonical(Plain(right));

    private static string Canonical(object? value) => value switch
    {
        null => "~",
        string text => JsonSerializer.Serialize(text),
        IDictionary<string, object?> dictionary => "{" + string.Join(",", dictionary.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => JsonSerializer.Serialize(pair.Key) + ":" + Canonical(pair.Value))) + "}",
        IEnumerable<object?> items => "[" + string.Join(",", items.Select(Canonical)) + "]",
        _ => JsonSerializer.Serialize(value.ToString()),
    };
}
