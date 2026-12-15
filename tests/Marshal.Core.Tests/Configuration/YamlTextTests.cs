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
}
