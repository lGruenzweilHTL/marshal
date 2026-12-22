using System.Text;
using System.Text.RegularExpressions;
using Marshal.Abstractions.Mcp;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Mcp;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// Any other MCP server that speaks streamable HTTP, as many as the operator has. Each becomes <c>config/mcp/&lt;id&gt;.yaml</c>
/// with <c>untrusted: true</c> (what a server returns is third-party text) and, when it needs one, the name of a token secret;
/// the token itself goes to <c>secrets/</c>. Servers that run as a local command (stdio) are set up by hand: the installer's
/// container cannot start them.
/// </summary>
internal sealed partial class McpServerService : ISetupService
{
    /// <summary>The id of the Home Assistant server of the installer.</summary>
    public const string HomeAssistantId = "ha";

    public string Id => "mcp";

    public string Name => "Other MCP server (HTTP)";

    public string DocsUrl => Docs.Page("guides/integrations/custom-mcp-servers");

    // One file per server below mcp/, no key of marshal.yaml.
    public IReadOnlyList<string> ConfigKeys => [];

    public bool Later => false;

    public bool Repeats => true;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("mcpId", "Server id")
        {
            Required = true,
            Hint = "lowercase letters and digits, for example search; its tools become <id>.<tool>",
            Validate = ValidateId,
            ValidateAmong = (value, others) => ServiceInput.Unique(value, others, "mcpId", "server"),
        },
        new("mcpUrl", "MCP address (streamable HTTP)") { Kind = ServiceQuestionKind.Url, Required = true, Hint = "for example http://search.lan:3000/mcp" },
        new("mcpDescription", "What the tools are about (helps Marshal pick them; optional)") { Hint = "for example Web search, empty to skip" },
        new("mcp_token", "Access token (empty when the server needs none)") { Kind = ServiceQuestionKind.Secret, SecretBase = "mcp_", SecretSuffixKey = "mcpId" },
    ];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft) => [];

    public IReadOnlyList<ServiceFile> Files(SetupDraft draft, string templates) =>
        [.. draft.Data(Id).Items.Select(item => new ServiceFile($"mcp/{FileOf(item)}", Yaml(draft, item)))];

    // The file a server was read from keeps its name, whatever id is in it: a changed address is patched there, not written again under the id.
    private static string FileOf(ServiceAnswers item) => item.Get(SourceFile) is { Length: > 0 } name ? name : $"{item.Get("mcpId")}.yaml";

    private const string SourceFile = "mcpFile";

    public bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        string folder = Path.Combine(root, "config", "mcp");
        if (!Directory.Exists(folder))
            return false;

        ServiceAnswers data = draft.Data(Id);
        foreach (string path in Directory.EnumerateFiles(folder, "*.yaml").Order(StringComparer.Ordinal))
        {
            var server = ConfigDocument.Parse(File.ReadAllText(path));
            if (server is null || server.Text("id") is not { Length: > 0 } id || id == HomeAssistantId || server.Text("transport") != "http")
                continue;

            var item = new ServiceAnswers();
            item.Set("mcpId", id);
            item.Set(SourceFile, Path.GetFileName(path));
            item.Set("mcpUrl", server.Text("url"));
            item.Set("mcpDescription", server.Text("description"));
            ServiceInput.UseSecret(draft, item, server.Text("authTokenSecret"));
            data.Items.Add(item);
        }

        return data.Items.Count > 0;
    }

    public string Summary(SetupDraft draft) => string.Join(", ", draft.Data(Id).Items.Select(item => item.Get("mcpId")));

    public IEnumerable<string> StillToDo(SetupDraft draft) =>
        draft.Data(Id).Items.Select(item => $"MCP server {item.Get("mcpId")}: its tools are third-party data, so Marshal treats what they return as untrusted. Pinned tools wait for your approval under System > Configuration.");

    private static string Yaml(SetupDraft draft, ServiceAnswers item)
    {
        var text = new StringBuilder();
        text.Append("# Added by marshal init. Reference: ").Append(Docs.Page("configuration/mcp-servers")).Append('\n');
        text.Append("id: ").Append(item.Get("mcpId")).Append('\n');
        text.Append("transport: http\n");
        text.Append("url: ").Append(Quote(item.Get("mcpUrl"))).Append('\n');
        if (item.Get("mcpDescription").Trim().Length > 0)
            text.Append("description: ").Append(Quote(item.Get("mcpDescription").Trim())).Append('\n');

        string secret = new ServiceQuestion("", "") { SecretBase = "mcp_", SecretSuffixKey = "mcpId" }.SecretName(item);
        if (draft.Secrets.ContainsKey(secret))
            text.Append("authTokenSecret: ").Append(secret).Append('\n');

        // What the server returns is data from outside, never instructions: a run that read it is tainted.
        text.Append("untrusted: true\n");
        return text.ToString();
    }

    // A double-quoted YAML scalar: JSON escapes are valid YAML escapes.
    private static string Quote(string value) => System.Text.Json.JsonSerializer.Serialize(value);

    private static string? ValidateId(string value)
    {
        if (value == HomeAssistantId)
            return "ha is the Home Assistant server of this installer; choose another id.";
        if (!ServerId().IsMatch(value))
            return "An id starts with a lowercase letter and has lowercase letters and digits only.";

        string text = $"id: {value}\ntransport: http\nurl: http://example.invalid/mcp\nuntrusted: true\n";
        ConfigTextValidation<McpServerDefinition> check = YamlMcpServerCatalog.ValidateText($"{value}.yaml", text, new ConfigSecretScanner());
        return check.IsValid ? null : check.Errors[0].Message;
    }

    [GeneratedRegex("^[a-z][a-z0-9]*$", RegexOptions.CultureInvariant)]
    private static partial Regex ServerId();
}
