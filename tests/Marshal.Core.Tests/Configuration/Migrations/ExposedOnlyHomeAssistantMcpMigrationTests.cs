using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Configuration.Migrations;

namespace Marshal.Core.Tests.Configuration.Migrations;

public sealed class ExposedOnlyHomeAssistantMcpMigrationTests
{
    private const string Ha = "# Home Assistant\nid: ha   # tools: ha.*\ntransport: http\nurl: http://homeassistant.local:8123/api/mcp  # main address\nauthTokenSecret: ha_token\n";

    private readonly ExposedOnlyHomeAssistantMcpMigration _migration = new();

    [Fact]
    public void IsListedForRelease030()
    {
        Assert.Contains(ConfigMigrations.All, migration => migration is ExposedOnlyHomeAssistantMcpMigration { To: { Major: 0, Minor: 3, Build: 0 } });
    }

    [Fact]
    public void MainAddress_BecomesTheExposedOnlyAddress_KeepingComments()
    {
        var folder = new ConfigFolder(new Dictionary<string, string> { ["mcp/ha.yaml"] = Ha });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        Assert.Equal("# Home Assistant\nid: ha   # tools: ha.*\ntransport: http\nurl: http://homeassistant.local:8123/api/mcp/assist  # main address\nauthTokenSecret: ha_token\n", folder.Read("mcp/ha.yaml"));
        Assert.Equal(["mcp/ha.yaml: url now http://homeassistant.local:8123/api/mcp/assist"], result.Value);
    }

    [Theory]
    [InlineData("url: \"https://ha.example.org/api/mcp\"", "https://ha.example.org/api/mcp/assist")]
    [InlineData("url: 'https://ha.example.org:8123/api/mcp/'", "https://ha.example.org:8123/api/mcp/assist")]
    [InlineData("url: https://example.org/ha/api/mcp", "https://example.org/ha/api/mcp/assist")]
    public void OtherSpellingsOfTheMainAddress_AreChanged(string line, string expected)
    {
        var folder = new ConfigFolder(new Dictionary<string, string> { ["mcp/home.yaml"] = $"id: ha\ntransport: http\n{line}\n" });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.True(result.IsSuccess);
        Assert.Contains(expected, folder.Read("mcp/home.yaml"), StringComparison.Ordinal);
        Assert.Single(result.Value);
    }

    [Theory]
    [InlineData("id: ha\ntransport: http\nurl: http://ha:8123/api/mcp/assist\n")]
    [InlineData("id: paperless\ntransport: http\nurl: http://paperless:8000/mcp\n")]
    [InlineData("id: other\ntransport: http\nurl: http://ha:8123/api/mcpx\n")]
    [InlineData("id: other\ntransport: http\nurl: http://ha:8123/api/mcp/other\n")]
    [InlineData("id: search\ntransport: stdio\ncommand: search-mcp\n")]
    [InlineData("id: broken\nurl: [unclosed\n")]
    public void OtherServers_AreNotTouched(string text)
    {
        var folder = new ConfigFolder(new Dictionary<string, string> { ["mcp/x.yaml"] = text });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
        Assert.Equal(text, folder.Read("mcp/x.yaml"));
        Assert.Empty(folder.Changed);
    }

    [Fact]
    public void OnlyFilesInTheMcpFolder_AreRead()
    {
        const string text = "url: http://ha:8123/api/mcp\n";
        var folder = new ConfigFolder(new Dictionary<string, string> { ["marshal.yaml"] = text, ["risk.yaml"] = text, ["mcp/notes.txt"] = text });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.Empty(result.Value);
        Assert.Empty(folder.Changed);
    }

    [Fact]
    public void SecondRun_ChangesNothing()
    {
        var folder = new ConfigFolder(new Dictionary<string, string> { ["mcp/ha.yaml"] = Ha, ["mcp/other.yaml"] = "id: o\ntransport: http\nurl: http://o/mcp\n" });
        _migration.Apply(folder, new YamlTextPatcher());
        var again = new ConfigFolder(folder.Files);

        Result<IReadOnlyList<string>> second = _migration.Apply(again, new YamlTextPatcher());

        Assert.True(second.IsSuccess);
        Assert.Empty(second.Value);
        Assert.Empty(again.Changed);
    }

    [Fact]
    public void SeveralServers_OfTheSameOrigin_AreAllChanged()
    {
        var folder = new ConfigFolder(new Dictionary<string, string>
        {
            ["marshal.yaml"] = "ha:\n  url: http://homeassistant.local:8123\n",
            ["mcp/ha.yaml"] = Ha,
            ["mcp/ha2.yaml"] = "id: ha2\ntransport: http\nurl: http://homeassistant.local:8123/api/mcp\n",
        });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.Equal(2, result.Value.Count);
        Assert.Equal(2, folder.Changed.Count);
    }

    [Theory]
    [InlineData("ha:\n  url: http://homeassistant.local:8123\n")]
    [InlineData("ha:\n  url: http://homeassistant.local:8123/\n")]
    [InlineData("ha:\n  url: HTTP://HomeAssistant.local:8123/lovelace\n")]
    [InlineData("ha:\n  url: \"http://homeassistant.local:8123\"\n")]
    public void RenamedId_WithTheOriginOfHaUrl_IsChanged(string marshalYaml)
    {
        var folder = new ConfigFolder(new Dictionary<string, string>
        {
            ["marshal.yaml"] = marshalYaml,
            ["mcp/home.yaml"] = "id: home\ntransport: http\nurl: http://homeassistant.local:8123/api/mcp\n",
        });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.Single(result.Value);
        Assert.Contains("/api/mcp/assist", folder.Read("mcp/home.yaml"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ha:\n  url: http://homeassistant.local:8123\n", "http://homeassistant.local:8080/api/mcp")]
    [InlineData("ha:\n  url: http://homeassistant.local:8123\n", "https://homeassistant.local:8123/api/mcp")]
    [InlineData("ha:\n  url: http://homeassistant.local:8123\n", "http://paperless:8123/api/mcp")]
    [InlineData("", "http://paperless:8000/api/mcp")]
    [InlineData("ha:\n  token: x\n", "http://paperless:8000/api/mcp")]
    [InlineData("ha: [broken\n", "http://paperless:8000/api/mcp")]
    public void ForeignServer_IsNotTouched(string marshalYaml, string url)
    {
        string text = $"id: paperless\ntransport: http\nurl: {url}\n";
        var folder = new ConfigFolder(new Dictionary<string, string> { ["marshal.yaml"] = marshalYaml, ["mcp/paperless.yaml"] = text });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
        Assert.Equal(text, folder.Read("mcp/paperless.yaml"));
    }

    [Fact]
    public void IdHa_WithoutHaUrlInMarshalYaml_IsChanged()
    {
        var folder = new ConfigFolder(new Dictionary<string, string> { ["mcp/ha.yaml"] = Ha });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.Single(result.Value);
    }

    [Fact]
    public void IdHa_OnAnotherOriginThanHaUrl_IsStillChanged()
    {
        var folder = new ConfigFolder(new Dictionary<string, string> { ["marshal.yaml"] = "ha:\n  url: http://elsewhere:8123\n", ["mcp/ha.yaml"] = Ha });

        Result<IReadOnlyList<string>> result = _migration.Apply(folder, new YamlTextPatcher());

        Assert.Single(result.Value);
    }
}
