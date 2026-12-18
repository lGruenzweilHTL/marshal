using Marshal.Abstractions;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using YamlDotNet.Core;

namespace Marshal.Core.Tests.Configuration;

/// <summary>An unclosed flow sequence makes YamlDotNet throw InvalidOperationException; every reader must see a syntax error.</summary>
public sealed class YamlTextTests
{
    private const string Unclosed = "a: 1\nx: [1\nb: two\n";

    [Fact]
    public void Load_UnclosedFlowSequence_ThrowsYamlExceptionWithPosition()
    {
        YamlException error = Assert.Throws<YamlException>(() => YamlText.Load(Unclosed));

        Assert.True(error.Start.Line >= 2);
    }

    [Fact]
    public void EveryReader_UnclosedFlowSequence_ReportsInvalidYaml()
    {
        Assert.Equal("config.invalid_yaml", new ConfigSecretScanner().Scan("a.yaml", Unclosed).Error.Code);
        Assert.NotNull(YamlKeyLocator.SyntaxError(Unclosed));
        Assert.Null(YamlKeyLocator.Find(Unclosed, "a"));
        Assert.True(YamlJson.Parse(Unclosed).IsFailure);
        Assert.Equal(ErrorType.Validation, new YamlTextPatcher().Apply(Unclosed, [new YamlSetOperation("a", 2)]).Error.Type);
    }

    [Fact]
    public void Parse_InvalidYaml_ReportsLineAndColumn()
    {
        Result<System.Text.Json.Nodes.JsonNode?> result = YamlJson.Parse("a: 1\nb: [1, 2\nc: 3\n");

        Assert.Equal("config.invalid_yaml", result.Error.Code);
        Assert.Matches(@"line \d+, column \d+", result.Error.Message);
    }

    [Theory]
    [InlineData(101)]
    [InlineData(200_000)]
    public void Load_NestedTooDeeply_ThrowsInsteadOfOverflowingTheStack(int depth)
    {
        YamlException error = Assert.Throws<YamlException>(() => YamlText.Load("a: " + new string('[', depth) + new string(']', depth)));

        Assert.Equal(1, error.Start.Line);
        Assert.Contains("nested", error.Message, StringComparison.Ordinal);
        Assert.Throws<YamlException>(() => YamlText.Load(string.Concat(Enumerable.Range(0, 120).Select(level => new string(' ', level) + "a:\n"))));
    }

    [Fact]
    public void Load_NestedAsDeepAsAllowed_Works()
    {
        Assert.Single(YamlText.Load("a: " + new string('[', 99) + new string(']', 99)).Documents);
    }
}
