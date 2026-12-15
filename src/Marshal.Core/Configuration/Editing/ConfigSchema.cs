using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using YamlDotNet.Serialization;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// JSON Schema of the types a config file binds, for the form view. Built with <see cref="JsonSchemaExporter"/> with camelCase
/// names (the YAML names), validation attributes mapped to <c>minimum</c>, <c>maximum</c>, <c>pattern</c> and <c>enum</c>, and
/// <c>x-marshal</c> hints: <c>secretName</c> (properties ending in <c>Secret</c>), <c>duration</c> (<see cref="TimeSpan"/>) and
/// <c>restartRequired</c> (sections of a file that applies after a restart).
/// </summary>
public static class ConfigSchema
{
    /// <summary>Name of the hint property.</summary>
    public const string Hint = "x-marshal";

    /// <summary>Hint on a string that names a secret.</summary>
    public const string SecretName = "secretName";

    /// <summary>Hint on a <see cref="TimeSpan"/> (<c>hh:mm:ss</c>).</summary>
    public const string Duration = "duration";

    /// <summary>Hint on a section that only applies after a restart.</summary>
    public const string RestartRequired = "restartRequired";

    private const string SecretSuffix = "Secret";

    private static readonly JsonSerializerOptions _options = CreateOptions();

    /// <summary>The schema of <paramref name="type"/>.</summary>
    public static JsonNode Of(Type type)
    {
        JsonNode exported = JsonSchemaExporter.GetJsonSchemaAsNode(_options, type, new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = Transform,
        });
        return Inline(exported, exported, []);
    }

    /// <summary>
    /// One object schema made of <paramref name="sections"/>: each is a property at its path, or merged into the root. With
    /// <paramref name="restartRequired"/> the root and every section carry the <c>restartRequired</c> hint.
    /// </summary>
    public static JsonNode Compose(IEnumerable<ConfigSchemaSection> sections, bool restartRequired)
    {
        var root = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
        var properties = (JsonObject)root["properties"]!;
        foreach (ConfigSchemaSection section in sections)
        {
            JsonNode schema = Of(section.Type);
            if (section.Path is null)
            {
                foreach ((string name, JsonNode? property) in schema["properties"]?.AsObject() ?? [])
                    properties[name] = MarkRestart(property!.DeepClone(), restartRequired);
                continue;
            }

            JsonObject container = properties;
            string[] segments = section.Path.Split(':');
            for (int index = 0; index < segments.Length - 1; index++)
            {
                if (container[segments[index]] is not JsonObject parent)
                {
                    parent = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() };
                    container[segments[index]] = MarkRestart(parent, restartRequired);
                }

                container = (JsonObject)(parent["properties"] ??= new JsonObject());
            }

            container[segments[^1]] = MarkRestart(schema, restartRequired);
        }

        return MarkRestart(root, restartRequired);
    }

    // The exporter points a type that occurs more than once at its first occurrence ("$ref": "#/properties/a/items"). The
    // form renderer reads plain trees, so those are copied in; only a type that contains itself keeps its "$ref".
    private static JsonNode Inline(JsonNode node, JsonNode root, HashSet<string> resolving)
    {
        switch (node)
        {
            case JsonObject schema:
                string? reference = schema["$ref"]?.GetValue<string>();
                if (reference is not null && reference != "#" && reference.StartsWith("#/", StringComparison.Ordinal) && resolving.Add(reference))
                {
                    JsonNode? target = Resolve(root, reference);
                    if (target is JsonObject targetObject)
                    {
                        var result = (JsonObject)Inline(targetObject, root, resolving);
                        resolving.Remove(reference);
                        foreach ((string key, JsonNode? value) in schema)
                        {
                            if (key != "$ref")
                                result[key] = value?.DeepClone();
                        }

                        return result;
                    }

                    resolving.Remove(reference);
                }

                var copy = new JsonObject();
                foreach ((string key, JsonNode? value) in schema)
                    copy[key] = value is null ? null : Inline(value, root, resolving);
                return copy;
            case JsonArray array:
                return new JsonArray([.. array.Select(item => item is null ? null : Inline(item, root, resolving))]);
            default:
                return node.DeepClone();
        }
    }

    private static JsonNode? Resolve(JsonNode root, string reference)
    {
        JsonNode? current = root;
        foreach (string segment in reference[2..].Split('/'))
        {
            string key = segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            current = current switch
            {
                JsonObject map => map[key],
                JsonArray list when int.TryParse(key, out int index) && index >= 0 && index < list.Count => list[index],
                _ => null,
            };
        }

        return current;
    }

    private static JsonNode MarkRestart(JsonNode node, bool restartRequired)
    {
        if (restartRequired && node is JsonObject schema)
            schema[Hint] = RestartRequired;
        return node;
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(UseYamlAliases);
        return new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            TypeInfoResolver = resolver,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        };
    }

    // Properties with a YamlMember alias (the skill frontmatter: allowed-tools) are written under that name.
    private static void UseYamlAliases(JsonTypeInfo info)
    {
        foreach (JsonPropertyInfo property in info.Properties)
        {
            if (property.AttributeProvider?.GetCustomAttributes(typeof(YamlMemberAttribute), inherit: true).FirstOrDefault() is YamlMemberAttribute { Alias: { Length: > 0 } alias })
                property.Name = alias;
        }
    }

    private static JsonNode Transform(JsonSchemaExporterContext context, JsonNode schema)
    {
        if (schema is not JsonObject node)
            return schema;

        Type type = Nullable.GetUnderlyingType(context.TypeInfo.Type) ?? context.TypeInfo.Type;
        if (type == typeof(TimeSpan))
            node[Hint] = Duration;

        if (context.PropertyInfo is { } property)
        {
            if (property.Name.EndsWith(SecretSuffix, StringComparison.OrdinalIgnoreCase) && IsString(node))
                node[Hint] = SecretName;

            ICustomAttributeProvider? attributes = property.AttributeProvider;
            if (attributes?.GetCustomAttributes(typeof(RangeAttribute), inherit: true).FirstOrDefault() is RangeAttribute range)
                ApplyRange(node, range);
            if (attributes?.GetCustomAttributes(typeof(RegularExpressionAttribute), inherit: true).FirstOrDefault() is RegularExpressionAttribute expression)
                node["pattern"] = expression.Pattern;
            if (attributes?.GetCustomAttributes(typeof(AllowedValuesAttribute), inherit: true).FirstOrDefault() is AllowedValuesAttribute allowed)
                node["enum"] = new JsonArray([.. allowed.Values.Select(value => JsonValue.Create(value is Enum ? value.ToString() : value))]);
            if (attributes?.GetCustomAttributes(typeof(MinLengthAttribute), inherit: true).FirstOrDefault() is MinLengthAttribute min && IsString(node))
                node["minLength"] = min.Length;
            if (attributes?.GetCustomAttributes(typeof(MaxLengthAttribute), inherit: true).FirstOrDefault() is MaxLengthAttribute max && IsString(node))
                node["maxLength"] = max.Length;
        }

        return node;
    }

    private static void ApplyRange(JsonObject node, RangeAttribute range)
    {
        if (range.OperandType == typeof(TimeSpan))
            return;

        node["minimum"] = Number(range.Minimum);
        node["maximum"] = Number(range.Maximum);
    }

    private static JsonValue? Number(object value) => value switch
    {
        int or long or short or byte => JsonValue.Create(Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)),
        _ => JsonValue.Create(Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture)),
    };

    private static bool IsString(JsonObject node) => node["type"] switch
    {
        JsonValue value => value.TryGetValue(out string? text) && text == "string",
        JsonArray array => array.Any(item => item?.GetValue<string>() == "string"),
        _ => false,
    };
}
