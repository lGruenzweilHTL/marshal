using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Mcp;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class McpAndPluginServiceTests
{
    private static readonly string _templates = Path.Combine(AppContext.BaseDirectory, "templates", "plugins");

    private static SetupDraft Draft() => new() { FastModel = "m", StandardModel = "m", ModelEndpoint = "http://ollama:11434", EmbeddingEndpoint = "http://ollama:11434", EmbeddingModel = "e" };

    private static IReadOnlyList<SetupFile> Render(SetupDraft draft)
    {
        var renderer = new SetupRenderer(new YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example"), _templates);
        Marshal.Abstractions.Result<IReadOnlyList<SetupFile>> result = renderer.Render(draft, "1.2.3", null);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : "");
        return result.Value;
    }

    private static ServiceAnswers Server(string id, string url, string description = "")
    {
        var answers = new ServiceAnswers();
        answers.Set("mcpId", id);
        answers.Set("mcpUrl", url);
        answers.Set("mcpDescription", description);
        return answers;
    }

    private static string? Check(string id, params ServiceAnswers[] others) =>
        new McpServerService().Questions.Single(question => question.Id == "mcpId").Validate!(id)
        ?? new McpServerService().Questions.Single(question => question.Id == "mcpId").ValidateAmong!(id, others);

    [Theory]
    [InlineData("search", true)]
    [InlineData("ha", false)]
    [InlineData("Search", false)]
    [InlineData("my-server", false)]
    [InlineData("1abc", false)]
    [InlineData("memory", false)]
    [InlineData("", false)]
    public void Id_IsValidated_AndHaIsRefused(string id, bool valid)
    {
        Assert.Equal(valid, Check(id) is null);
    }

    [Fact]
    public void Id_MustBeUniqueAmongTheServersAdded()
    {
        Assert.NotNull(Check("search", Server("search", "http://s.lan/mcp")));
        Assert.Null(Check("other", Server("search", "http://s.lan/mcp")));
    }

    [Fact]
    public void File_IsUntrusted_NamesTheTokenOnly_AndPassesTheCatalogValidation()
    {
        SetupDraft draft = Draft();
        draft.Services.Add("mcp");
        ServiceAnswers item = Server("search", "http://search.lan:3000/mcp", "Web search: \"quoted\"");
        item.SecretNames.Add("mcp_search");
        draft.Secrets["mcp_search"] = "tok-value-123";
        draft.Data("mcp").Items.Add(item);
        draft.Data("mcp").Items.Add(Server("wiki", "https://wiki.example.com/mcp"));

        IReadOnlyList<SetupFile> files = Render(draft);

        SetupFile search = files.Single(file => file.Path == "config/mcp/search.yaml");
        Assert.DoesNotContain("tok-value-123", search.Content, StringComparison.Ordinal);
        Assert.Contains("authTokenSecret: mcp_search", search.Content, StringComparison.Ordinal);
        Assert.Contains("untrusted: true", search.Content, StringComparison.Ordinal);
        Assert.True(YamlMcpServerCatalog.ValidateText("search.yaml", search.Content, new ConfigSecretScanner()).IsValid);
        SetupFile wiki = files.Single(file => file.Path == "config/mcp/wiki.yaml");
        Assert.DoesNotContain("authTokenSecret", wiki.Content, StringComparison.Ordinal);
        Assert.True(YamlMcpServerCatalog.ValidateText("wiki.yaml", wiki.Content, new ConfigSecretScanner()).IsValid);
        Assert.Equal("tok-value-123", files.Single(file => file.Path == "secrets/mcp_search").Content);
    }

    [Fact]
    public void Quickstart_CopiesTheTemplateIntoConfigPlugins()
    {
        SetupDraft draft = Draft();
        draft.Services.Add("plugin");

        IReadOnlyList<SetupFile> files = Render(draft);

        string[] plugin = [.. files.Select(file => file.Path).Where(path => path.StartsWith("config/plugins/", StringComparison.Ordinal))];
        Assert.Contains("config/plugins/example/plugin.yaml", plugin);
        Assert.Contains("config/plugins/example/plugin.js", plugin);
        Assert.Contains("config/plugins/example/skills/example-weather/SKILL.md", plugin);
        Assert.Contains("config/plugins/marshal.d.ts", plugin);
    }

    [Fact]
    public void Quickstart_IsNotWrittenWhenNotTicked()
    {
        Assert.DoesNotContain(Render(Draft()), file => file.Path.StartsWith("config/plugins/", StringComparison.Ordinal));
    }

    [Fact]
    public void BothServices_AreInTheList_AndTheQuickstartIsStillToDo()
    {
        Assert.Contains(SetupServices.All, service => service.Id == "mcp");
        SetupDraft draft = Draft();
        draft.Services.Add("plugin");

        Assert.Single(SetupServices.StillToDo(draft), item => item.Contains("Approve", StringComparison.Ordinal));
    }

    [Fact]
    public void Wizard_AsksTheMcpServerAndWritesItsFile()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("haUrl", "http://ha.lan:8123").Script("ha_token", "t")
            .Script("services", "mcp").Script("mcpId", "search").Script("mcpUrl", "http://search.lan/mcp").Script("mcp_search", "tok");

        SetupDraft draft = new SetupWizard(prompter, SetupProbes.None).Run();

        Assert.Equal("search", Assert.Single(draft.Data("mcp").Items).Get("mcpId"));
        Assert.Equal("tok", draft.Secrets["mcp_search"]);
    }
}
