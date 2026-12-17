using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Marshal.Abstractions.Tools;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Tools;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Marshal.Plugins.Bundles;

/// <summary>
/// Reads <c>plugin.yaml</c> and reports every problem with its position. Unknown keys are problems, missing optional
/// values get the cautious choice.
/// </summary>
public static partial class PluginManifestParser
{
    private const int MaxNameLength = 60;
    private const int MaxVersionLength = 40;
    private const int MaxLineLength = 300;
    private const int MaxToolDescriptionLength = 2000;

    private static readonly string[] _methods = ["GET", "POST", "PUT", "PATCH", "DELETE"];

    // Set by the HTTP client itself; a value from a plugin could change where or how the request is read.
    private static readonly HashSet<string> _refusedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Host", "Connection", "Content-Length", "Content-Type", "Transfer-Encoding", "Upgrade", "Expect", "TE", "Trailer",
    };

    /// <summary>Parses and validates <paramref name="yaml"/> for a plugin from <paramref name="origin"/>.</summary>
    public static PluginManifestResult Parse(string yaml, PluginOrigin origin)
    {
        if (YamlKeyLocator.SyntaxError(yaml) is { } syntax)
            return Failed(new PluginProblem(PluginManifest.FileName, null, syntax.Line, syntax.Column, syntax.Message));
        if (FindAnchor(yaml) is { } anchor)
            return Failed(new PluginProblem(PluginManifest.FileName, null, (int)anchor.Line, (int)anchor.Column, "uses a YAML anchor or alias; write the value out."));

        YamlStream stream = YamlText.Load(yaml);
        if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode root)
            return Failed(new PluginProblem(PluginManifest.FileName, null, 1, 1, "must be one YAML mapping."));

        List<PluginProblem> problems = [];
        PluginManifest? manifest = Read(new ManifestNode(root, "", root.Start, problems), origin);
        return new PluginManifestResult(problems.Count == 0 ? manifest : null, [.. problems.Distinct()]);
    }

    private static PluginManifestResult Failed(PluginProblem problem) => new(null, [problem]);

    private static PluginManifest? Read(ManifestNode root, PluginOrigin origin)
    {
        string[] known = ["apiVersion", "id", "name", "version", "description", "connections", "settings", "tools"];
        Dictionary<string, ManifestNode>? fields = root.Fields(origin.IsBundled ? [.. known, "namespace"] : known);
        if (fields is null)
            return null;

        ReadApiVersion(root, fields);
        string id = ReadId(root, fields, origin);
        string name = ReadText(root, fields, "name", MaxNameLength);
        string version = ReadText(root, fields, "version", MaxVersionLength);
        string description = ReadText(root, fields, "description", MaxLineLength);
        string @namespace = id;
        if (fields.TryGetValue("namespace", out ManifestNode? space))
        {
            @namespace = space.Text ?? "";
            if (!ToolId.IsValidNamespace(@namespace))
                space.Reject("must match [a-z][a-z0-9]*.");
        }

        List<PluginSetting> settings = ReadNamed(fields, "settings", ReadSetting);
        List<PluginConnection> connections = ReadNamed(fields, "connections", (key, node) => ReadConnection(key, node, settings));
        List<PluginToolManifest> tools = ReadNamed(fields, "tools", ReadTool);
        return new PluginManifest(id, @namespace, name, version, description, connections, settings, tools);
    }

    private static void ReadApiVersion(ManifestNode root, Dictionary<string, ManifestNode> fields)
    {
        if (!fields.TryGetValue("apiVersion", out ManifestNode? node))
        {
            root.RejectMissing("apiVersion");
            return;
        }

        if (node.Scalar() is not JsonValue value || !value.TryGetValue(out long version) || !PluginManifest.SupportedApiVersions.Contains((int)Math.Clamp(version, int.MinValue, int.MaxValue)))
            node.Reject($"'{node.Text}' is not a supported plugin API version; supported: {string.Join(", ", PluginManifest.SupportedApiVersions)}.");
    }

    private static string ReadId(ManifestNode root, Dictionary<string, ManifestNode> fields, PluginOrigin origin)
    {
        if (!fields.TryGetValue("id", out ManifestNode? node))
        {
            root.RejectMissing("id");
            return "";
        }

        string id = node.Text ?? "";
        if (!ToolId.IsValidNamespace(id))
            node.Reject("must match [a-z][a-z0-9]*.");
        else if (id != origin.Folder)
            node.Reject($"'{id}' must equal the folder name '{origin.Folder}'.");
        else if (!origin.IsBundled && origin.BundledIds.Contains(id))
            node.Reject($"'{id}' is the id of a bundled plugin.");
        else if (!origin.IsBundled && ReservedNamespaces.All.Contains(id))
            node.Reject($"'{id}' is reserved for built-in tools.");

        return id;
    }

    private static PluginSetting? ReadSetting(string key, ManifestNode node)
    {
        if (!KeyPattern().IsMatch(key))
            node.Reject("must be a key of letters and digits that starts with a lowercase letter.");
        if (node.Fields("type", "description", "default") is not { } fields)
            return null;

        string description = ReadText(node, fields, "description", MaxLineLength);
        if (!fields.TryGetValue("type", out ManifestNode? typeNode))
        {
            node.RejectMissing("type");
            return null;
        }

        PluginSettingType? type = typeNode.Text switch
        {
            "string" => PluginSettingType.Text,
            "number" => PluginSettingType.Number,
            "integer" => PluginSettingType.WholeNumber,
            "boolean" => PluginSettingType.Flag,
            _ => null,
        };
        if (type is null)
        {
            typeNode.Reject("must be string, number, integer or boolean.");
            return null;
        }

        JsonElement? value = null;
        if (fields.TryGetValue("default", out ManifestNode? defaultNode))
        {
            value = PluginSettingValue.Parse(type.Value, defaultNode.Text);
            if (value is null)
                defaultNode.Reject($"must be {PluginSettingValue.Describe(type.Value)}.");
        }

        return new PluginSetting(key, type.Value, description, value);
    }

    private static PluginConnection? ReadConnection(string key, ManifestNode node, List<PluginSetting> settings)
    {
        if (!KeyPattern().IsMatch(key))
            node.Reject("must be a name of letters and digits that starts with a lowercase letter.");
        if (node.Fields("url", "auth") is not { } fields)
            return null;

        Uri? url = null;
        if (fields.TryGetValue("url", out ManifestNode? urlNode))
        {
            if (PluginUrl.TryParse(urlNode.Text, out url) is { } problem)
                urlNode.Reject(problem);
            else if (url!.Scheme != Uri.UriSchemeHttps)
                urlNode.Reject("must be an https URL; leave it out to let the user set any URL.");
        }

        PluginAuth auth = fields.TryGetValue("auth", out ManifestNode? authNode) ? ReadAuth(authNode, settings) : PluginAuth.None;
        return new PluginConnection(key, url, auth);
    }

    private static PluginAuth ReadAuth(ManifestNode node, List<PluginSetting> settings)
    {
        if (node.Fields("type", "name", "format") is not { } fields)
            return PluginAuth.None;
        if (!fields.TryGetValue("type", out ManifestNode? typeNode))
        {
            node.RejectMissing("type");
            return PluginAuth.None;
        }

        PluginAuthType? type = typeNode.Text switch
        {
            "none" => PluginAuthType.None,
            "header" => PluginAuthType.Header,
            "basic" => PluginAuthType.Basic,
            "query" => PluginAuthType.Query,
            _ => null,
        };
        if (type is null)
        {
            typeNode.Reject("must be none, header, basic or query.");
            return PluginAuth.None;
        }

        fields.TryGetValue("name", out ManifestNode? nameNode);
        fields.TryGetValue("format", out ManifestNode? formatNode);
        if (type is PluginAuthType.None or PluginAuthType.Basic)
        {
            nameNode?.Reject("is only used with header and query.");
            formatNode?.Reject("is only used with header and query.");
            return type == PluginAuthType.None ? PluginAuth.None : new PluginAuth(PluginAuthType.Basic, null, PluginAuth.SecretPlaceholder);
        }

        string name = nameNode?.Text ?? "";
        if (nameNode is null)
            node.RejectMissing("name");
        else if (!TokenPattern().IsMatch(name))
            nameNode.Reject("must be a name without spaces or special characters.");
        else if (type == PluginAuthType.Header && _refusedHeaders.Contains(name))
            nameNode.Reject($"'{name}' cannot be set by a plugin.");

        string format = formatNode?.Text ?? PluginAuth.SecretPlaceholder;
        if (formatNode is not null && CheckFormat(format, settings) is { } problem)
            formatNode.Reject(problem);

        return new PluginAuth(type.Value, name, format);
    }

    private static string? CheckFormat(string format, List<PluginSetting> settings)
    {
        if (format.Any(char.IsControl))
            return "must be one line.";
        if (!format.Contains(PluginAuth.SecretPlaceholder, StringComparison.Ordinal))
            return "must contain {secret}.";

        foreach (Match match in PlaceholderPattern().Matches(format))
        {
            string key = match.Groups[1].Value;
            if (key != "secret" && !(key.StartsWith("settings.", StringComparison.Ordinal) && settings.Exists(setting => setting.Key == key["settings.".Length..])))
                return $"has the unknown placeholder {match.Value}; use {{secret}} or {{settings.<key>}} of a declared setting.";
        }

        return null;
    }

    private static PluginToolManifest? ReadTool(string key, ManifestNode node)
    {
        if (!ToolNamePattern().IsMatch(key))
        {
            node.Reject("must be a name of lowercase letters, digits and _ with at most 48 characters that starts with a letter.");
            return null;
        }

        if (node.Fields("description", "parameters", "tier", "trustedOutput", "methods", "persists", "fillers") is not { } fields)
            return null;

        string description = ReadText(node, fields, "description", MaxToolDescriptionLength, oneLine: false);
        JsonElement parameters = ReadParameters(node, fields);

        RiskTier tier = RiskTier.Confirm;
        if (fields.TryGetValue("tier", out ManifestNode? tierNode))
        {
            if (tierNode.Text is "safe")
                tier = RiskTier.Safe;
            else if (tierNode.Text is not "confirm")
                tierNode.Reject("must be safe or confirm.");
        }

        bool trusted = fields.TryGetValue("trustedOutput", out ManifestNode? trustedNode) && trustedNode.Boolean() == true;
        List<string> methods = fields.TryGetValue("methods", out ManifestNode? methodsNode) ? ReadMethods(methodsNode) : ["GET"];
        bool persists = fields.TryGetValue("persists", out ManifestNode? persistsNode) && persistsNode.Boolean() == true;
        Dictionary<string, string> fillers = fields.TryGetValue("fillers", out ManifestNode? fillersNode) ? ReadFillers(fillersNode) : [];
        return new PluginToolManifest(key, description, parameters, tier, trusted, methods, persists || methods.Exists(method => method != "GET"), fillers);
    }

    private static JsonElement ReadParameters(ManifestNode node, Dictionary<string, ManifestNode> fields)
    {
        if (!fields.TryGetValue("parameters", out ManifestNode? parametersNode))
        {
            node.RejectMissing("parameters");
            return default;
        }

        if (parametersNode.ToJson() is not JsonObject schema || schema["type"] is not JsonValue type || !type.TryGetValue(out string? text) || text != "object")
        {
            parametersNode.Reject("must be a JSON schema with type: object.");
            return default;
        }

        ParameterSchema.Check(parametersNode);
        return JsonSerializer.SerializeToElement(schema);
    }

    private static List<string> ReadMethods(ManifestNode node)
    {
        if (node.Items() is not { } items)
            return ["GET"];
        if (items.Count == 0)
            node.Reject("must name at least one method.");

        List<string> methods = [];
        foreach (ManifestNode item in items)
        {
            if (item.Text is { } method && _methods.Contains(method, StringComparer.Ordinal))
            {
                if (!methods.Contains(method))
                    methods.Add(method);
            }
            else
            {
                item.Reject($"must be one of {string.Join(", ", _methods)}.");
            }
        }

        return methods;
    }

    private static Dictionary<string, string> ReadFillers(ManifestNode node)
    {
        var fillers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node.Fields("de", "en") is not { } fields)
            return fillers;

        foreach (string language in fields.Keys)
            fillers[language] = ReadText(node, fields, language, MaxLineLength);
        return fillers;
    }

    private static List<T> ReadNamed<T>(Dictionary<string, ManifestNode> fields, string key, Func<string, ManifestNode, T?> read)
        where T : class
    {
        if (!fields.TryGetValue(key, out ManifestNode? node) || node.Entries() is not { } entries)
            return [];

        return [.. entries.Select(entry => read(entry.Key, entry.Value)).OfType<T>()];
    }

    private static string ReadText(ManifestNode parent, Dictionary<string, ManifestNode> fields, string key, int maxLength, bool oneLine = true)
    {
        if (!fields.TryGetValue(key, out ManifestNode? node))
        {
            parent.RejectMissing(key);
            return "";
        }

        string text = node.Text?.Trim() ?? "";
        if (text.Length == 0)
            node.Reject("must be text and not empty.");
        else if (text.Length > maxLength)
            node.Reject($"must have at most {maxLength} characters.");
        else if (oneLine && text.Any(char.IsControl))
            node.Reject("must be one line.");

        return text;
    }

    // Aliases can make a small file expand to a huge tree, and a reviewer has to follow them.
    private static Mark? FindAnchor(string yaml)
    {
        var parser = new Parser(new StringReader(yaml));
        while (parser.MoveNext())
        {
            if (parser.Current is AnchorAlias || (parser.Current is NodeEvent { Anchor.IsEmpty: false }))
                return parser.Current.Start;
        }

        return null;
    }

    [GeneratedRegex("^[a-z][a-zA-Z0-9]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex ToolNamePattern();

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,80}$", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"\{([^{}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();
}
