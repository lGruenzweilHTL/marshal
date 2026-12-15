using System.Collections;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Tests.Configuration;

public sealed class ConfigEditingOptionsTests
{
    private const string Base = """
        embedding:
          provider: ollama
          model: bge-m3
        models:
          fast:
            tier: fast
            provider: ollama
            model: qwen3
          standard:
            tier: standard
            provider: ollama
            model: qwen3
        owner:
          displayName: Lukas
          language: en
        instance:
          timeZone: Europe/Vienna

        """;

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1001)]
    public void HistoryLimit_OutOfRange_FailsWithKeyPath(int limit)
    {
        ConfigValidationError error = Assert.Single(Validate($"{Base}configEditing:\n  historyLimit: {limit}\n"));

        Assert.Equal("configEditing.historyLimit", error.Path);
        Assert.Equal(19, error.Line);
        Assert.Contains("between 1 and 1000", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(1000)]
    public void HistoryLimit_InRange_IsValid(int limit) =>
        Assert.Empty(Validate($"{Base}configEditing:\n  historyLimit: {limit}\n"));

    [Fact]
    public void Default_Is50() => Assert.Equal(50, new ConfigEditingOptions().HistoryLimit);

    private static IReadOnlyList<ConfigValidationError> Validate(string text) =>
        new MarshalYamlFileKind(new ConfigSecretScanner(), new Hashtable()).Validate("marshal.yaml", text);
}
