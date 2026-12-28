using Marshal.Abstractions.Mcp;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Mcp;

namespace Marshal.Core.Tests.Mcp;

public sealed class YamlMcpServerTextValidationTests
{
    private static readonly ConfigSecretScanner _scanner = new();

    [Fact]
    public void ValidateText_ValidServer_ReturnsDefinition()
    {
        ConfigTextValidation<McpServerDefinition> result = Validate("id: search\ntransport: http\nurl: https://search.example.com/mcp\nauthTokenSecret: search_token\n");

        Assert.True(result.IsValid);
        Assert.Equal("search", result.Value!.Id);
        Assert.Equal("search.yaml", result.Value.File);
    }

    [Fact]
    public void ValidateText_LiteralSecret_ReportsKeyPathAndLineWithoutValue()
    {
        ConfigTextValidation<McpServerDefinition> result = Validate("id: search\ntransport: http\nurl: https://search.example.com/mcp\napiToken: hunter2hunter2\n");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Equal("apiToken", error.Path);
        Assert.Equal(4, error.Line);
        Assert.DoesNotContain("hunter2", error.Message, StringComparison.Ordinal);
        Assert.Equal("mcp.literal_secret", result.Failure!.Code);
    }

    [Fact]
    public void ValidateText_InvalidYaml_ReportsLine()
    {
        ConfigTextValidation<McpServerDefinition> result = Validate("id: search\nurl: [broken\n");

        Assert.NotNull(Assert.Single(result.Errors).Line);
    }

    [Fact]
    public void ValidateText_BadId_ReportsIdKey()
    {
        ConfigTextValidation<McpServerDefinition> result = Validate("transport: http\nid: Bad-Id\nurl: https://x.example.com\n");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Equal("id", error.Path);
        Assert.Equal(2, error.Line);
        Assert.Equal("mcp.invalid_server", result.Failure!.Code);
        Assert.StartsWith("search.yaml: id 'Bad-Id'", result.Failure.Message, StringComparison.Ordinal);
    }


    [Theory]
    [InlineData("untrustedTools:\n")]
    [InlineData("envSecrets:\n")]
    [InlineData("args:\n")]
    public void ValidateText_EmptyListKey_ReadAsEmpty(string key)
    {
        Assert.True(Validate($"id: search\ntransport: http\nurl: https://x.example.com\n{key}").IsValid);
    }

    [Theory]
    [InlineData("untrustedTools:\n  -\n", "untrustedTools")]
    [InlineData("envSecrets:\n  -\n", "envSecrets")]
    [InlineData("args:\n  -\n", "args")]
    public void ValidateText_EmptyListEntry_Error(string key, string path)
    {
        ConfigValidationError error = Assert.Single(Validate($"id: search\ntransport: http\nurl: https://x.example.com\n{key}").Errors);

        Assert.Equal(path, error.Path);
    }

    [Fact]
    public void ValidateText_MissingUrl_ReportsUrlKey()
    {
        ConfigValidationError error = Assert.Single(Validate("id: search\ntransport: http\n").Errors);

        Assert.Equal("url", error.Path);
    }

    [Fact]
    public void ValidateText_EmptyText_ReportsEmpty()
    {
        Assert.False(Validate("").IsValid);
    }

    private static ConfigTextValidation<McpServerDefinition> Validate(string yaml) =>
        YamlMcpServerCatalog.ValidateText("search.yaml", yaml, _scanner);
}
