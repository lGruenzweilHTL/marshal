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

public sealed class ConfigFileKindTests : IDisposable
{
    private static readonly ConfigSecretScanner _scanner = new();
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-kinds-").FullName;
    private readonly List<IDisposable> _disposables = [];

    private string Mcp => Path.Combine(_root, "mcp");

    private string Skills => Path.Combine(_root, "skills");

    private string Templates => Path.Combine(_root, "templates");

    [Theory]
    [InlineData("risk.yaml", "risk")]
    [InlineData("satellites.yaml", "satellites")]
    [InlineData("mcp/search.yaml", "mcp")]
    [InlineData("skills/rss/SKILL.md", "skill")]
    [InlineData("skills/rss/references/format.md", "skill")]
    [InlineData("templates/garden.md", "template")]
    public void Matches_EachPath_BelongsToExactlyItsKind(string path, string expected)
    {
        IReadOnlyList<IConfigFileKind> kinds = AllKinds();

        IConfigFileKind kind = Assert.Single(kinds, candidate => candidate.Matches(path));

        Assert.Equal(expected, kind.Name);
    }

    [Theory]
    [InlineData("tasks/briefing.yaml")]
    [InlineData("tasks/briefing.yml")]
    [InlineData("tasks")]
    [InlineData("tasks/")]
    [InlineData("Risk.yaml")]
    [InlineData("./risk.yaml")]
    [InlineData("/risk.yaml")]
    [InlineData("mcp/sub/search.yaml")]
    [InlineData("mcp/search.yml")]
    [InlineData("mcp/.search.yaml")]
    [InlineData("mcp/.search.guid.tmp")]
    [InlineData("mcp/")]
    [InlineData("templates/garden.yaml")]
    [InlineData("templates/sub/garden.md")]
    [InlineData("skills/SKILL.md")]
    [InlineData("skills/rss")]
    [InlineData("skills/../../data/marshal.db")]
    [InlineData("skills/rss/../../risk.yaml")]
    [InlineData("skills/rss/.hidden")]
    [InlineData("skills//SKILL.md")]
    [InlineData("skills\\rss\\SKILL.md")]
    [InlineData("other.yaml")]
    [InlineData("secrets/key.yaml")]
    [InlineData("")]
    public void Matches_UnrelatedOrUnsafePath_MatchesNoKind(string path)
    {
        Assert.DoesNotContain(AllKinds(), kind => kind.Matches(path));
    }

    [Fact]
    public void Matches_MarshalYaml_BelongsOnlyToMarshalKind()
    {
        // The main file's kind lives in Marshal.Api; here only its siblings must not claim it.
        Assert.DoesNotContain(AllKinds(), kind => kind.Matches("marshal.yaml"));
    }

    [Fact]
    public void RequiresRestart_OnlyForReloadlessKinds()
    {
        Assert.All(AllKinds(), kind => Assert.False(kind.RequiresRestart));
    }

    [Fact]
    public void Risk_InvalidTier_ReportsKeyPathAndLine()
    {
        var kind = new RiskFileKind(RiskFile());

        ConfigValidationError error = Assert.Single(kind.Validate("risk.yaml", "risk:\n  - match:\n      tool: ha.*\n    tier: sometimes\n"));

        Assert.Equal("risk[0].tier", error.Path);
        Assert.Equal(4, error.Line);
    }

    [Fact]
    public void Risk_ReloadAfterWrite_AppliesAndReportsInvalid()
    {
        YamlConfigFile<RiskRulesFile> file = RiskFile();
        var kind = new RiskFileKind(file);
        File.WriteAllText(Path.Combine(_root, "risk.yaml"), "risk:\n  - match:\n      tool: ha.*\n    tier: safe\n");

        Assert.True(kind.Reload("risk.yaml").IsSuccess);
        Assert.Single(file.CurrentValue.Risk);

        File.WriteAllText(Path.Combine(_root, "risk.yaml"), "risk: [broken\n");
        Result failed = kind.Reload("risk.yaml");

        Assert.True(failed.IsFailure);
        Assert.Single(file.CurrentValue.Risk);
    }

    [Fact]
    public void Satellites_InvalidVerbosity_ReportsKeyPath()
    {
        var kind = new SatellitesFileKind(SatellitesFile_());

        ConfigValidationError error = Assert.Single(kind.Validate("satellites.yaml", "satellites:\n  kitchen:\n    verbosity: loud\n"));

        Assert.Equal("satellites.kitchen.verbosity", error.Path);
        Assert.Equal(3, error.Line);
    }

    [Fact]
    public void Mcp_ValidateAndReload()
    {
        Directory.CreateDirectory(Mcp);
        using YamlMcpServerCatalog catalog = McpCatalog();
        var kind = new McpServerFileKind(catalog, _scanner);
        const string Valid = "id: search\ntransport: http\nurl: https://search.example.com/mcp\n";

        Assert.Empty(kind.Validate("mcp/search.yaml", Valid));
        Assert.Equal("url", Assert.Single(kind.Validate("mcp/search.yaml", "id: search\ntransport: http\n")).Path);

        File.WriteAllText(Path.Combine(Mcp, "search.yaml"), Valid);
        Assert.True(kind.Reload("mcp/search.yaml").IsSuccess);
        Assert.Single(catalog.Servers);

        File.WriteAllText(Path.Combine(Mcp, "search.yaml"), "id: Bad\n");
        Assert.True(kind.Reload("mcp/search.yaml").IsFailure);
    }

    [Fact]
    public void Mcp_IdUsedByAnotherFile_IsReported()
    {
        Directory.CreateDirectory(Mcp);
        File.WriteAllText(Path.Combine(Mcp, "a.yaml"), "id: search\ntransport: http\nurl: https://a.example.com\n");
        using YamlMcpServerCatalog catalog = McpCatalog();
        var kind = new McpServerFileKind(catalog, _scanner);

        ConfigValidationError error = Assert.Single(kind.Validate("mcp/b.yaml", "id: search\ntransport: http\nurl: https://b.example.com\n"));

        Assert.Equal("id", error.Path);
        Assert.Equal(1, error.Line);
        Assert.Empty(kind.Validate("mcp/a.yaml", "id: search\ntransport: http\nurl: https://a2.example.com\n"));
    }

    [Fact]
    public void Skill_ValidateSkillFileAndOtherFiles()
    {
        using FileSkillCatalog catalog = SkillCatalog();
        var kind = new SkillFileKind(catalog, _scanner);

        Assert.Empty(kind.Validate("skills/rss/SKILL.md", "---\nname: rss\ndescription: d\n---\nBody"));
        Assert.Equal("name", Assert.Single(kind.Validate("skills/rss/SKILL.md", "---\nname: other\ndescription: d\n---\nBody")).Path);
        Assert.Empty(kind.Validate("skills/rss/references/format.md", "Most important first."));
        Assert.Single(kind.Validate("skills/rss/references/format.md", "key sk-ant-api03-abcdefghijklmnop"));
        ConfigValidationError yamlSecret = Assert.Single(kind.Validate("skills/rss/config.yaml", "a: 1\npassword: hunter2hunter2\n"));
        Assert.Equal("password", yamlSecret.Path);
        Assert.Equal(2, yamlSecret.Line);
        Assert.Single(kind.Validate("skills/rss/big.md", new string('x', FileSkillCatalog.MaxFileBytes + 1)));
    }

    [Fact]
    public void Skill_Reload_ReportsErrorsOfThatSkillOnly()
    {
        using FileSkillCatalog catalog = SkillCatalog();
        var kind = new SkillFileKind(catalog, _scanner);
        Directory.CreateDirectory(Path.Combine(Skills, "rss"));
        Directory.CreateDirectory(Path.Combine(Skills, "broken"));
        File.WriteAllText(Path.Combine(Skills, "broken", "SKILL.md"), "no frontmatter");
        File.WriteAllText(Path.Combine(Skills, "rss", "SKILL.md"), "---\nname: rss\ndescription: d\n---\nBody");

        Assert.True(kind.Reload("skills/rss/SKILL.md").IsSuccess);
        Assert.NotNull(catalog.Find("rss"));
        Assert.True(kind.Reload("skills/broken/SKILL.md").IsFailure);
    }

    [Fact]
    public void Template_ValidateAndReload()
    {
        using FileTemplateCatalog catalog = TemplateCatalog();
        var kind = new TemplateFileKind(catalog, _scanner);
        const string Valid = "---\nname: garden\ndescription: Waters plants.\n---\nBody";

        Assert.Empty(kind.Validate("templates/garden.md", Valid));
        Assert.Equal("name", Assert.Single(kind.Validate("templates/other.md", Valid)).Path);

        Directory.CreateDirectory(Templates);
        File.WriteAllText(Path.Combine(Templates, "garden.md"), Valid);
        Assert.True(kind.Reload("templates/garden.md").IsSuccess);
        Assert.NotNull(catalog.Find("garden"));

        File.WriteAllText(Path.Combine(Templates, "garden.md"), "broken");
        Assert.True(kind.Reload("templates/garden.md").IsFailure);
    }

    [Theory]
    [InlineData("mcp/search.yaml", true)]
    [InlineData("mcp/my-server_2.yaml", true)]
    [InlineData("mcp/Search.yaml", false)]
    [InlineData("mcp/a b.yaml", false)]
    [InlineData("skills/rss-digest/SKILL.md", true)]
    [InlineData("skills/Rss/SKILL.md", false)]
    [InlineData("skills/double--hyphen/SKILL.md", false)]
    [InlineData("skills/rss-digest/references/Any Name.md", true)]
    [InlineData("templates/garden_care.md", true)]
    [InlineData("templates/Garden.md", false)]
    [InlineData("templates/a b.md", false)]
    public void ValidateName_FollowsTheKindsNamingRules(string path, bool valid)
    {
        IConfigFileKind kind = Assert.Single(AllKinds(), candidate => candidate.Matches(path));

        Assert.Equal(valid, kind.ValidateName(path) is null);
    }

    public void Dispose()
    {
        foreach (IDisposable disposable in _disposables)
            disposable.Dispose();

        Directory.Delete(_root, recursive: true);
    }

    private List<IConfigFileKind> AllKinds()
    {
        Directory.CreateDirectory(Mcp);
        List<IConfigFileKind> kinds =
        [
            new RiskFileKind(RiskFile()),
            new SatellitesFileKind(SatellitesFile_()),
            new McpServerFileKind(McpCatalog(), _scanner),
            new SkillFileKind(SkillCatalog(), _scanner),
            new TemplateFileKind(TemplateCatalog(), _scanner),
        ];
        return kinds;
    }

    private YamlConfigFile<RiskRulesFile> RiskFile() =>
        Own(YamlConfigFile.Load<RiskRulesFile>(Path.Combine(_root, "risk.yaml"), _scanner, RiskRulesFile.Validate, NullLogger.Instance, watch: false));

    private YamlConfigFile<SatellitesFile> SatellitesFile_() =>
        Own(YamlConfigFile.Load<SatellitesFile>(Path.Combine(_root, "satellites.yaml"), _scanner, SatellitesFile.Validate, NullLogger.Instance, watch: false));

    private YamlMcpServerCatalog McpCatalog() =>
        Own(new YamlMcpServerCatalog(Mcp, _scanner, new FakeSecretStore(), NullLogger<YamlMcpServerCatalog>.Instance, watch: false));

    private FileSkillCatalog SkillCatalog() =>
        Own(new FileSkillCatalog(Skills, null, "skills/**/*", _scanner, NullLogger<FileSkillCatalog>.Instance));

    private FileTemplateCatalog TemplateCatalog() =>
        Own(new FileTemplateCatalog(Templates, null, "templates/*.md", _scanner, NullLogger<FileTemplateCatalog>.Instance));

    private T Own<T>(T disposable)
        where T : IDisposable
    {
        _disposables.Add(disposable);
        return disposable;
    }
}
