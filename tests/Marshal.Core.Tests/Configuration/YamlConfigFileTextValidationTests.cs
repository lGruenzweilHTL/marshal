using Marshal.Abstractions;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Guard;
using Marshal.Core.Satellites;
using Microsoft.Extensions.Logging.Abstractions;

namespace Marshal.Core.Tests.Configuration;

public sealed class YamlConfigFileTextValidationTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("marshal-yaml-text-").FullName;

    [Fact]
    public void ValidateText_ValidRisk_HasValueAndNoErrors()
    {
        ConfigTextValidation<RiskRulesFile> result = ValidateRisk("risk:\n  - match:\n      tool: ha.*\n    tier: safe\n");

        Assert.True(result.IsValid);
        Assert.Single(result.Value!.Risk);
    }

    [Fact]
    public void ValidateText_BadTier_ReportsKeyPathAndLine()
    {
        ConfigTextValidation<RiskRulesFile> result = ValidateRisk("risk:\n  - match:\n      tool: ha.*\n    tier: safe\n  - match:\n      tool: mail.*\n    tier: sometimes\n");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Equal("risk[1].tier", error.Path);
        Assert.Equal(7, error.Line);
        Assert.Contains("safe, confirm or forbidden", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateText_BadSatelliteVerbosity_ReportsKeyPathWithDottedId()
    {
        ConfigTextValidation<SatellitesFile> result = ValidateSatellites("satellites:\n  assist_satellite.kitchen:\n    verbosity: loud\n");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Equal("satellites.assist_satellite.kitchen.verbosity", error.Path);
        Assert.Equal(3, error.Line);
    }


    [Theory]
    [InlineData("risk:\n")]
    [InlineData("risk:\n  # - match:\n")]
    public void ValidateText_EmptyRiskKey_NoRules(string yaml)
    {
        ConfigTextValidation<RiskRulesFile> result = ValidateRisk(yaml);

        Assert.True(result.IsValid);
        Assert.Empty(result.Value!.Risk);
    }

    [Theory]
    [InlineData("risk:\n  -\n", "risk[0]")]
    [InlineData("risk:\n  - tier: safe\n    match:\n", "risk[0].match.tool")]
    public void ValidateText_EmptyRiskEntry_Error(string yaml, string expected)
    {
        ConfigTextValidation<RiskRulesFile> result = ValidateRisk(yaml);

        Assert.Equal(expected, Assert.Single(result.Errors).Path);
    }

    [Fact]
    public void ValidateText_EmptySatellitesKey_NoSatellites()
    {
        ConfigTextValidation<SatellitesFile> result = ValidateSatellites("satellites:\n");

        Assert.True(result.IsValid);
        Assert.Empty(result.Value!.Satellites);
    }

    [Fact]
    public void ValidateText_SatelliteWithoutSettings_Error()
    {
        ConfigTextValidation<SatellitesFile> result = ValidateSatellites("satellites:\n  kitchen:\n");

        Assert.Equal("satellites.kitchen", Assert.Single(result.Errors).Path);
    }

    [Fact]
    public void ValidateText_LiteralSecret_ReportsKeyPathAndLineWithoutValue()
    {
        ConfigTextValidation<SatellitesFile> result = ValidateSatellites("satellites:\n  kitchen:\n    verbosity: short\n    apiPassword: hunter2hunter2\n");

        ConfigValidationError error = Assert.Single(result.Errors, candidate => candidate.Path == "satellites.kitchen.apiPassword");
        Assert.Equal(4, error.Line);
        Assert.DoesNotContain("hunter2", string.Join(" ", result.Errors.Select(candidate => candidate.Message)), StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateText_InvalidYaml_ReportsLine()
    {
        ConfigTextValidation<RiskRulesFile> result = ValidateRisk("risk:\n  - match: [broken\n");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.NotNull(error.Line);
    }

    [Fact]
    public void ValidateText_UnknownKey_ReportsLine()
    {
        ConfigTextValidation<RiskRulesFile> result = ValidateRisk("risks: []\n");

        ConfigValidationError error = Assert.Single(result.Errors);
        Assert.Equal(1, error.Line);
    }

    [Theory]
    [InlineData("risk.yaml", "risk:\n  - match:\n      tool: ha.*\n    tier: sometimes\n")]
    [InlineData("risk.yaml", "risk: [broken\n")]
    [InlineData("risk.yaml", "risks: []\n")]
    [InlineData("risk.yaml", "risk:\n  - match:\n      tool: ha.*\n    tier: safe\n    apiToken: x\n")]
    public void Reload_SameTextAsValidateText_ReturnsTheSameError(string name, string text)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, "risk: []\n");
        using var file = YamlConfigFile.Load<RiskRulesFile>(path, new ConfigSecretScanner(), RiskRulesFile.Validate, NullLogger.Instance, watch: false);
        File.WriteAllText(path, text);

        Result reloaded = file.Reload();
        ConfigTextValidation<RiskRulesFile> validated = file.ValidateText(text);

        Assert.True(reloaded.IsFailure);
        Assert.False(validated.IsValid);
        Assert.Equal(reloaded.Error.Code, validated.Failure!.Code);
        Assert.Equal(reloaded.Error.Message, validated.Failure.Message);
    }

    [Fact]
    public void Reload_SatellitesSameTextAsValidateText_ReturnsTheSameError()
    {
        const string Text = "satellites:\n  kitchen:\n    verbosity: loud\n";
        string path = Path.Combine(_directory, "satellites.yaml");
        using var file = YamlConfigFile.Load<SatellitesFile>(path, new ConfigSecretScanner(), SatellitesFile.Validate, NullLogger.Instance, watch: false);
        File.WriteAllText(path, Text);

        Result reloaded = file.Reload();
        ConfigTextValidation<SatellitesFile> validated = file.ValidateText(Text);

        Assert.Equal(reloaded.Error.Message, validated.Failure!.Message);
        Assert.Equal("satellites.kitchen.verbosity", Assert.Single(validated.Errors).Path);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static ConfigTextValidation<RiskRulesFile> ValidateRisk(string text) =>
        YamlConfigFile.ValidateText<RiskRulesFile>("risk.yaml", text, new ConfigSecretScanner(), RiskRulesFile.Validate);

    private static ConfigTextValidation<SatellitesFile> ValidateSatellites(string text) =>
        YamlConfigFile.ValidateText<SatellitesFile>("satellites.yaml", text, new ConfigSecretScanner(), SatellitesFile.Validate);
}
