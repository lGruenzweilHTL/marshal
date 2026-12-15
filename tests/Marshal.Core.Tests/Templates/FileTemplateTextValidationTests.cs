using Marshal.Abstractions.Templates;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Templates;

namespace Marshal.Core.Tests.Templates;

public sealed class FileTemplateTextValidationTests
{
    private static readonly ConfigSecretScanner _scanner = new();

    [Fact]
    public void ValidateText_ValidTemplate_ReturnsTemplate()
    {
        ConfigTextValidation<AgentTemplate> result = Validate("garden.md", "---\nname: garden\ndescription: Waters plants.\n---\nBody text.\n");

        Assert.True(result.IsValid);
        Assert.Equal("garden", result.Value!.Name);
    }

    [Fact]
    public void ValidateText_SecretInFrontmatter_ReportsKeyPathAndFileLine()
    {
        ConfigTextValidation<AgentTemplate> result = Validate("garden.md", "---\nname: garden\ndescription: d\napiKey: abc\n---\nBody");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Equal("apiKey", error.Path);
        Assert.Equal(4, error.Line);
        Assert.Equal("template.literal_secret", result.Failure!.Code);
    }

    [Fact]
    public void ValidateText_SecretInBody_ReportsLineWithoutValue()
    {
        ConfigTextValidation<AgentTemplate> result = Validate("garden.md", "---\nname: garden\ndescription: d\n---\nBody\nkey sk-ant-api03-abcdefghijklmnop\n");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Equal(6, error.Line);
        Assert.DoesNotContain("sk-ant", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateText_InvalidFrontmatter_ReportsLine()
    {
        ConfigValidationError error = Assert.Single(Validate("garden.md", "---\nname: garden\nmaxSteps: lots\ndescription: d\n---\nBody").Errors);

        Assert.NotNull(error.Line);
    }

    [Fact]
    public void ValidateText_NoFrontmatter_ReportsLineOne()
    {
        Assert.Equal(1, Assert.Single(Validate("garden.md", "no frontmatter").Errors).Line);
    }

    [Theory]
    [InlineData("garden.md", "---\nname: Garden\ndescription: d\n---\nB", "name", 2)]
    [InlineData("garden.md", "---\nname: other\ndescription: d\n---\nB", "name", 2)]
    [InlineData("garden.md", "---\nname: garden\n---\nB", "description", null)]
    [InlineData("garden.md", "---\nname: garden\ndescription: d\nmaxSteps: 99\n---\nB", "maxSteps", 4)]
    [InlineData("garden.md", "---\nname: garden\ndescription: d\nmodelTier: huge\n---\nB", "modelTier", 4)]
    public void ValidateText_BadField_ReportsKey(string file, string text, string path, int? line)
    {
        ConfigValidationError error = Assert.Single(Validate(file, text).Errors);

        Assert.Equal(path, error.Path);
        if (line is not null)
            Assert.Equal(line, error.Line);
    }

    private static ConfigTextValidation<AgentTemplate> Validate(string file, string text) =>
        FileTemplateCatalog.ValidateText(file, text, _scanner);
}
