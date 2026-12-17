using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Guard;
using Marshal.Core.Mcp;
using Marshal.Core.Satellites;
using Marshal.Core.Skills;
using Marshal.Core.Templates;
using Marshal.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Marshal.Core.Tests.Configuration.Editing;

public sealed class ConfigFormTests : IDisposable
{
    private static readonly ConfigSecretScanner _scanner = new();
    private static readonly ConfigFormReader _reader = new(new YamlTextPatcher());
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-forms-").FullName;
    private readonly List<IDisposable> _disposables = [];

    [Theory]
    [InlineData("risk.yaml", "risk")]
    [InlineData("satellites.yaml", "satellites")]
    [InlineData("mcp/search.yaml", "mcp")]
    [InlineData("skills/rss/SKILL.md", "skill")]
    [InlineData("templates/garden.md", "template")]
    public void Schema_FormKinds_ReturnAnObjectSchema(string path, string expected)
    {
        IConfigFileKind kind = Kind(path);

        JsonNode? schema = kind.Schema(path);

        Assert.Equal(expected, kind.Name);
        Assert.NotNull(schema);
        Assert.NotNull(schema["properties"]);
    }

    [Fact]
    public void Schema_OtherFilesOfASkill_HaveNone()
    {
        Assert.Null(Kind("skills/rss/SKILL.md").Schema("skills/rss/references/format.md"));
    }

    [Fact]
    public void Schema_Risk_DescribesTheRuleList()
    {
        JsonNode schema = Kind("risk.yaml").Schema("risk.yaml")!;

        JsonObject rule = schema["properties"]!["risk"]!["items"]!["properties"]!.AsObject();
        Assert.True(rule.ContainsKey("match"));
        Assert.True(rule.ContainsKey("tier"));
    }

    [Fact]
    public void Schema_Satellites_MapsIdsToEntries()
    {
        JsonNode schema = Kind("satellites.yaml").Schema("satellites.yaml")!;

        JsonObject entry = schema["properties"]!["satellites"]!["additionalProperties"]!["properties"]!.AsObject();
        Assert.True(entry.ContainsKey("denyTools"));
        Assert.True(entry.ContainsKey("verbosity"));
    }

    [Fact]
    public void Schema_EnumLikeStrings_ListTheirValues()
    {
        Assert.Equal(["safe", "confirm", "forbidden"], Values(Kind("risk.yaml").Schema("risk.yaml")!["properties"]!["risk"]!["items"]!["properties"]!["tier"]!));
        Assert.Equal(["stdio", "http"], Values(Kind("mcp/a.yaml").Schema("mcp/a.yaml")!["properties"]!["transport"]!));
        Assert.Equal(["short", "normal", "detailed"], Values(Kind("satellites.yaml").Schema("satellites.yaml")!["properties"]!["satellites"]!["additionalProperties"]!["properties"]!["verbosity"]!));
    }

    [Fact]
    public void Schema_Mcp_MarksSecretNames()
    {
        JsonNode schema = Kind("mcp/search.yaml").Schema("mcp/search.yaml")!;

        JsonObject properties = schema["properties"]!.AsObject();
        Assert.Equal("secretName", properties["authTokenSecret"]!["x-marshal"]!.GetValue<string>());
        Assert.Equal("secretName", properties["envSecrets"]!["items"]!["properties"]!["secret"]!["x-marshal"]!.GetValue<string>());
        Assert.True(properties.ContainsKey("untrustedTools"));
    }

    [Fact]
    public void Schema_Template_MarksTheWakeupIntervalAsDuration()
    {
        JsonNode schema = Kind("templates/garden.md").Schema("templates/garden.md")!;

        JsonObject properties = schema["properties"]!.AsObject();
        Assert.Equal("duration", properties["minWakeupInterval"]!["x-marshal"]!.GetValue<string>());
        Assert.True(properties.ContainsKey("modelTier"));
    }

    [Fact]
    public void Schema_Skill_UsesTheAgentSkillsNames()
    {
        JsonNode schema = Kind("skills/rss/SKILL.md").Schema("skills/rss/SKILL.md")!;

        JsonObject properties = schema["properties"]!.AsObject();
        Assert.True(properties.ContainsKey("allowed-tools"));
        Assert.True(properties.ContainsKey("description"));
    }

    [Fact]
    public void Read_YamlFile_ReturnsTypedValues()
    {
        const string Text = "id: ha  # server\nuntrusted: false\nargs: [a, b]\nenvSecrets:\n  - { variable: X, secret: x_secret }\nurl: \"8080\"\nretries: 3\nratio: 1.5\nnothing:\n";

        ConfigForm form = _reader.Read(Kind("mcp/ha.yaml"), "mcp/ha.yaml", Text)!;

        JsonObject values = form.Values!.AsObject();
        Assert.Equal("ha", values["id"]!.GetValue<string>());
        Assert.False(values["untrusted"]!.GetValue<bool>());
        Assert.Equal(["a", "b"], values["args"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal("x_secret", values["envSecrets"]![0]!["secret"]!.GetValue<string>());
        Assert.Equal("8080", values["url"]!.GetValue<string>());
        Assert.Equal(3, values["retries"]!.GetValue<long>());
        Assert.Equal(1.5, values["ratio"]!.GetValue<double>());
        Assert.True(values.ContainsKey("nothing"));
        Assert.Null(values["nothing"]);
        Assert.Empty(form.RawOnlyPaths);
        Assert.NotNull(form.Schema);
    }

    [Fact]
    public void Read_Markdown_UsesTheFrontmatter()
    {
        const string Text = "---\nname: garden\nmaxSteps: 4\ntools: [a.b]\n---\nBody: text\n";

        ConfigForm form = _reader.Read(Kind("templates/garden.md"), "templates/garden.md", Text)!;

        JsonObject values = form.Values!.AsObject();
        Assert.Equal("garden", values["name"]!.GetValue<string>());
        Assert.Equal(4, values["maxSteps"]!.GetValue<long>());
        Assert.False(values.ContainsKey("Body"));
    }

    [Fact]
    public void Read_MarkdownWithoutFrontmatter_HasEmptyValues()
    {
        ConfigForm form = _reader.Read(Kind("templates/garden.md"), "templates/garden.md", "Just a body\n")!;

        Assert.Empty(form.Values!.AsObject());
    }

    [Fact]
    public void Read_RawOnlyConstructs_AreListed()
    {
        const string Text = "risk:\n  - match: &m { tool: ha.* }\n    tier: safe\n";

        ConfigForm form = _reader.Read(Kind("risk.yaml"), "risk.yaml", Text)!;

        Assert.NotEmpty(form.RawOnlyPaths);
        Assert.NotNull(form.Values);
    }

    [Fact]
    public void Read_InvalidYaml_HasNoValues()
    {
        ConfigForm form = _reader.Read(Kind("risk.yaml"), "risk.yaml", "risk: [\n")!;

        Assert.Null(form.Values);
        Assert.Empty(form.RawOnlyPaths);
        Assert.NotNull(form.Schema);
    }

    [Fact]
    public void Read_FileWithoutSchema_ReturnsNull()
    {
        Assert.Null(_reader.Read(Kind("skills/rss/SKILL.md"), "skills/rss/references/format.md", "text"));
    }

    // ---- example files -----------------------------------------------------------------------------------------

    // Raw-only paths the example files are expected to have; none today.
    private static readonly Dictionary<string, string[]> _expectedRawOnly = [];

    public static TheoryData<string> ExampleFiles()
    {
        var data = new TheoryData<string>();
        string directory = Path.Combine(RepositoryRoot(), "deploy", "config.example");
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
            if (relative.EndsWith(".yaml", StringComparison.Ordinal) || relative.EndsWith(".md", StringComparison.Ordinal))
                data.Add(relative);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ExampleFiles))]
    public void ExampleFile_RawOnlyPaths_AreOnlyTheListedOnes(string relativePath)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy", "config.example", relativePath));
        string yaml = relativePath.EndsWith(".md", StringComparison.Ordinal)
            ? MarkdownFrontmatter.Split(text)?.Yaml ?? string.Empty
            : text;

        Result<IReadOnlyList<string>> result = new YamlTextPatcher().FindRawOnlyPaths(yaml);

        Assert.True(result.IsSuccess);
        Assert.Equal(_expectedRawOnly.GetValueOrDefault(relativePath, []), result.Value);
    }

    [Theory]
    [MemberData(nameof(ExampleFiles))]
    public void ExampleFile_FormKinds_ReadValues(string relativePath)
    {
        // The kinds of marshal.yaml and plugins.yaml are in other projects and tested there.
        if (relativePath.StartsWith("tasks/", StringComparison.Ordinal) || relativePath is "marshal.yaml" or "plugins.yaml")
            return;

        string text = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy", "config.example", relativePath));
        IConfigFileKind kind = Kind(relativePath);

        ConfigForm? form = _reader.Read(kind, relativePath, text);

        Assert.NotNull(form);
        Assert.NotNull(form.Values);
        Assert.Empty(form.RawOnlyPaths);
    }

    private static IEnumerable<string> Values(JsonNode schema) => schema["enum"]!.AsArray().Select(value => value!.GetValue<string>());

    public void Dispose()
    {
        foreach (IDisposable disposable in _disposables)
            disposable.Dispose();

        Directory.Delete(_root, recursive: true);
    }

    private IConfigFileKind Kind(string path)
    {
        Directory.CreateDirectory(Path.Combine(_root, "mcp"));
        IConfigFileKind[] kinds =
        [
            new RiskFileKind(Own(YamlConfigFile.Load<RiskRulesFile>(Path.Combine(_root, "risk.yaml"), _scanner, RiskRulesFile.Validate, NullLogger.Instance, watch: false))),
            new SatellitesFileKind(Own(YamlConfigFile.Load<SatellitesFile>(Path.Combine(_root, "satellites.yaml"), _scanner, SatellitesFile.Validate, NullLogger.Instance, watch: false))),
            new McpServerFileKind(Own(new YamlMcpServerCatalog(Path.Combine(_root, "mcp"), _scanner, new FakeSecretStore(), NullLogger<YamlMcpServerCatalog>.Instance, watch: false)), _scanner),
            new SkillFileKind(Own(new FileSkillCatalog(Path.Combine(_root, "skills"), null, "skills/**/*", _scanner, NullLogger<FileSkillCatalog>.Instance)), _scanner),
            new TemplateFileKind(Own(new FileTemplateCatalog(Path.Combine(_root, "templates"), null, "templates/*.md", _scanner, NullLogger<FileTemplateCatalog>.Instance)), _scanner),
        ];
        return Assert.Single(kinds, kind => kind.Matches(path));
    }

    private T Own<T>(T disposable)
        where T : IDisposable
    {
        _disposables.Add(disposable);
        return disposable;
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Marshal.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
