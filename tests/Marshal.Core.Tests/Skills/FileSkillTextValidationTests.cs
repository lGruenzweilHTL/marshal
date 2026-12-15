using Marshal.Abstractions.Skills;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Skills;

namespace Marshal.Core.Tests.Skills;

public sealed class FileSkillTextValidationTests
{
    private static readonly ConfigSecretScanner _scanner = new();

    [Fact]
    public void ValidateText_ValidSkill_ReturnsSkill()
    {
        ConfigTextValidation<Skill> result = Validate("rss", "---\nname: rss\ndescription: Summarizes RSS.\n---\n# Body\n");

        Assert.True(result.IsValid);
        Assert.Equal("rss", result.Value!.Name);
        Assert.StartsWith("# Body", result.Value.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateText_SecretInFrontmatter_ReportsKeyPathAndFileLine()
    {
        ConfigTextValidation<Skill> result = Validate("rss", "---\nname: rss\ndescription: d\ntoken: abcdef\n---\nBody");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Equal("token", error.Path);
        Assert.Equal(4, error.Line);
        Assert.Equal("skill.literal_secret", result.Failure!.Code);
    }

    [Fact]
    public void ValidateText_SecretInBody_ReportsFileLineWithoutValue()
    {
        ConfigTextValidation<Skill> result = Validate("rss", "---\nname: rss\ndescription: d\n---\nBody\nUse sk-ant-api03-abcdefghijklmnop now.\n");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Null(error.Path);
        Assert.Equal(6, error.Line);
        Assert.DoesNotContain("sk-ant", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-ant", result.Failure!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateText_InvalidFrontmatterYaml_ReportsFileLine()
    {
        ConfigTextValidation<Skill> result = Validate("rss", "---\nname: rss\ndescription: [broken\n---\nBody");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
        Assert.InRange(error.Line.Value, 2, 5);
    }

    [Fact]
    public void ValidateText_NoFrontmatter_ReportsLineOne()
    {
        ConfigValidationError error = Assert.Single(Validate("rss", "# Just markdown").Errors);

        Assert.Equal(1, error.Line);
        Assert.Contains("frontmatter", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Bad-Name", "---\nname: Bad-Name\ndescription: d\n---\nBody", "name", 2)]
    [InlineData("rss", "---\nname: other\ndescription: d\n---\nBody", "name", 2)]
    [InlineData("rss", "---\nname: rss\n---\nBody", "description", null)]
    public void ValidateText_BadField_ReportsKey(string directory, string text, string path, int? line)
    {
        ConfigValidationError error = Assert.Single(Validate(directory, text).Errors);

        Assert.Equal(path, error.Path);
        if (line is not null)
            Assert.Equal(line, error.Line);
    }

    [Fact]
    public void ValidateText_UnknownKey_ReportsError()
    {
        Assert.False(Validate("rss", "---\nname: rss\ndescription: d\nmodel: opus\n---\nBody").IsValid);
    }

    private static ConfigTextValidation<Skill> Validate(string directory, string text) =>
        FileSkillCatalog.ValidateText(directory, text, _scanner);
}
