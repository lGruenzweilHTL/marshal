using System.Collections;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Tests.Configuration;

public sealed class MarshalYamlFileKindTests
{
    private const string Valid = """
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

    [Fact]
    public void Validate_ValidFile_HasNoErrors()
    {
        Assert.Empty(Validate(Valid));
    }

    [Fact]
    public void Validate_InvalidOption_ReportsKeyPathAndLine()
    {
        IReadOnlyList<ConfigValidationError> errors = Validate(Valid + "agent:\n  maxSteps: 0\n");

        ConfigValidationError error = Assert.Single(errors);
        Assert.Equal("agent.maxSteps", error.Path);
        Assert.Equal(19, error.Line);
        Assert.Equal("must be between 1 and 50.", error.Message);
    }

    [Fact]
    public void Validate_MissingRequiredKey_ReportsItsParentLine()
    {
        IReadOnlyList<ConfigValidationError> errors = Validate(Valid.Replace("  model: bge-m3\n", "", StringComparison.Ordinal));

        ConfigValidationError error = Assert.Single(errors);
        Assert.Equal("embedding.model", error.Path);
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void Validate_LiteralSecret_ReportsKeyPathWithoutValue()
    {
        IReadOnlyList<ConfigValidationError> errors = Validate(Valid + "freshrss:\n  apiPassword: hunter2hunter2\n");

        ConfigValidationError error = Assert.Single(errors, candidate => candidate.Path == "freshrss.apiPassword");
        Assert.Equal(19, error.Line);
        Assert.DoesNotContain("hunter2", string.Join(" ", errors.Select(candidate => candidate.ToString())), StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_SecretSetDirectlyInConfiguration_ReportsKeyWithoutValue()
    {
        IReadOnlyList<ConfigValidationError> errors = Validate(Valid + "ha:\n  url: http://ha.local:8123\n  token: abc\n");

        Assert.Contains(errors, candidate => candidate.Path == "ha.token");
        Assert.DoesNotContain("abc", string.Join(" ", errors.Select(candidate => candidate.Message)), StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_InvalidYaml_ReportsPositionOnly()
    {
        ConfigValidationError error = Assert.Single(Validate("embedding: [sk-ant-literal\n"));

        Assert.Null(error.Path);
        Assert.NotNull(error.Line);
        Assert.DoesNotContain("sk-ant", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_EnvironmentVariableOverridesInvalidKey_IsApplied()
    {
        var environment = new Hashtable { ["MARSHAL__agent__maxSteps"] = "7" };

        Assert.Empty(Validate(Valid + "agent:\n  maxSteps: 0\n", environment));
    }

    [Fact]
    public void Validate_EnvironmentVariableMakesKeyInvalid_IsReported()
    {
        var environment = new Hashtable { ["MARSHAL__agent__maxSteps"] = "0" };

        IReadOnlyList<ConfigValidationError> errors = Validate(Valid, environment);

        Assert.Equal("agent.maxSteps", Assert.Single(errors).Path);
        Assert.Contains("MARSHAL__agent__maxSteps", errors[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Kind_MatchesOnlyMarshalYaml_AndNeedsRestart()
    {
        MarshalYamlFileKind kind = Kind(new Hashtable());

        Assert.True(kind.Matches("marshal.yaml"));
        Assert.False(kind.Matches("risk.yaml"));
        Assert.False(kind.Matches("mcp/marshal.yaml"));
        Assert.True(kind.RequiresRestart);
        Assert.True(kind.Reload("marshal.yaml").IsSuccess);
    }

    private static IReadOnlyList<ConfigValidationError> Validate(string text, Hashtable? environment = null) =>
        Kind(environment ?? []).Validate("marshal.yaml", text);

    private static MarshalYamlFileKind Kind(Hashtable environment) => new(new ConfigSecretScanner(), environment);
}
