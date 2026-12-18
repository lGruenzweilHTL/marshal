using System.Globalization;
using System.Text.Json.Nodes;
using Marshal.Abstractions;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;
using DotNetYamlNode = YamlDotNet.RepresentationModel.YamlNode;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// YAML text as JSON for the form view. Unquoted scalars become booleans, numbers and null the way the configuration binder
/// reads them; everything else stays text. Comments and anchors are not kept (aliases are expanded).
/// </summary>
internal static class YamlJson
{
    private const int MaxDepth = 64;
    private const int MaxNodes = 100_000;

    /// <summary>The value of the first document; an empty document is an empty object.</summary>
    public static Result<JsonNode?> Parse(string yaml)
    {
        YamlStream stream;
        try
        {
            stream = YamlText.Load(yaml);
        }
        catch (YamlException exception)
        {
            return new Error("config.invalid_yaml", $"The text is not valid YAML (line {exception.Start.Line}, column {exception.Start.Column}).", ErrorType.Validation);
        }

        if (stream.Documents.Count == 0)
            return new JsonObject();

        int nodes = 0;
        try
        {
            return Convert(stream.Documents[0].RootNode, 0, ref nodes);
        }
        catch (InvalidOperationException)
        {
            return new Error("config.invalid_yaml", "The YAML is nested or expanded too deeply.", ErrorType.Validation);
        }
    }

    private static JsonNode? Convert(DotNetYamlNode node, int depth, ref int nodes)
    {
        if (depth > MaxDepth || ++nodes > MaxNodes)
            throw new InvalidOperationException("too large");

        switch (node)
        {
            case YamlMappingNode mapping:
                var map = new JsonObject();
                foreach ((DotNetYamlNode key, DotNetYamlNode value) in mapping.Children)
                    map[(key as YamlScalarNode)?.Value ?? string.Empty] = Convert(value, depth + 1, ref nodes);
                return map;
            case YamlSequenceNode sequence:
                var list = new JsonArray();
                foreach (DotNetYamlNode item in sequence.Children)
                    list.Add(Convert(item, depth + 1, ref nodes));
                return list;
            case YamlScalarNode scalar:
                return Scalar(scalar);
            default:
                return null;
        }
    }

    private static JsonValue? Scalar(YamlScalarNode scalar)
    {
        string text = scalar.Value ?? string.Empty;
        if (scalar.Style != ScalarStyle.Plain || !scalar.Tag.IsEmpty)
            return JsonValue.Create(text);

        switch (text)
        {
            case "" or "~" or "null" or "Null" or "NULL":
                return null;
            case "true" or "True" or "TRUE":
                return JsonValue.Create(true);
            case "false" or "False" or "FALSE":
                return JsonValue.Create(false);
        }

        if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole) && !(text.Length > 1 && text.TrimStart('-', '+').StartsWith('0')))
            return JsonValue.Create(whole);
        bool floating = text.Contains('.', StringComparison.Ordinal) || text.Contains('e', StringComparison.OrdinalIgnoreCase);
        if (floating && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real) && double.IsFinite(real))
        {
            return JsonValue.Create(real);
        }

        return JsonValue.Create(text);
    }
}
