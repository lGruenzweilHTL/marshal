using System.Collections;
using Marshal.Abstractions.Configuration;
using Marshal.Api.Auth;
using Marshal.Api.Configuration;
using Marshal.Api.Health;
using Marshal.Api.Hosting;
using Marshal.Api.Tests.Http;
using Marshal.Core.Models;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Tests.Hosting;

public sealed class ConfigurationStageTests
{
    [Fact]
    public void Startup_EmbeddingMissing_ReportsEveryEmbeddingKey()
    {
        using var factory = new MarshalApiFactory(new() { ["embedding:provider"] = "", ["embedding:model"] = "" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        StartupFailedException failure = StartupErrors.Reported(error);
        Assert.Contains(new StartupError("marshal.yaml", "embedding.provider", "must be ollama or openai-compatible."), failure.Errors);
        Assert.Contains(new StartupError("marshal.yaml", "embedding.model", "is required."), failure.Errors);
    }

    [Fact]
    public void Startup_HomeAssistantUrlWithoutTokenSecret_ReportsOneErrorLineNamingTheKey()
    {
        using var factory = new MarshalApiFactory(new() { ["ha:url"] = "http://127.0.0.1:1" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        StartupFailedException failure = StartupErrors.Reported(error);
        Assert.Equal(new StartupError("marshal.yaml", "ha.tokenSecret", "is required when ha.url is set."), Assert.Single(failure.Errors, reported => reported.Key is not null));
        Assert.DoesNotContain("   at ", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Startup_AttributeValidatedOptionInvalid_ReportsTheAttributeMessage()
    {
        using var factory = new MarshalApiFactory(new() { ["agent:maxSteps"] = "0" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(new StartupError("marshal.yaml", "agent.maxSteps", "must be between 1 and 50."), StartupErrors.Reported(error).Errors);
    }

    [Fact]
    public async Task Startup_InvalidRiskFileAndInvalidOption_ReportsBoth()
    {
        using var factory = new MarshalApiFactory(new() { ["embedding:model"] = "" });
        await File.WriteAllTextAsync(Path.Combine(factory.ConfigDirectory, "risk.yaml"), "risk: [\n", TestContext.Current.CancellationToken);

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        IReadOnlyList<StartupError> errors = StartupErrors.Reported(error).Errors;
        Assert.Contains(errors, reported => reported is { Source: "risk.yaml", Key: null });
        Assert.Contains(new StartupError("marshal.yaml", "embedding.model", "is required."), errors);
    }

    [Fact]
    public void Startup_ConfigurationStageFails_NeverOpensTheDatabase()
    {
        using var factory = new MarshalApiFactory(new() { ["embedding:model"] = "", ["ha:url"] = "http://127.0.0.1:1", ["ha:tokenSecret"] = "ha_token" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.DoesNotContain(StartupErrors.Reported(error).Errors, reported => reported.Key == "ha.tokenSecret");
        Assert.False(File.Exists(Path.Combine(factory.Root, "data", "marshal.db")));
    }

    [Fact]
    public void Startup_DisplayWithoutBaseUrl_ReportsMediaBaseUrl()
    {
        using var factory = new MarshalApiFactory(new() { ["displays:surfaces:living_tv:entity"] = "media_player.living_room_tv" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(StartupErrors.Reported(error).Errors, reported => reported is { Source: "marshal.yaml", Key: "displays.mediaBaseUrl" });
    }

    [Fact]
    public void Startup_DisplayWithPublicUrlFallback_Starts()
    {
        using var factory = new MarshalApiFactory(new()
        {
            ["displays:surfaces:living_tv:entity"] = "media_player.living_room_tv",
            ["notifications:publicUrl"] = "https://marshal.example.com/",
        });

        Assert.NotNull(factory.CreateClient());
    }

    [Fact]
    public void Startup_DisplayWithWrongEntity_ReportsTheKey()
    {
        using var factory = new MarshalApiFactory(new()
        {
            ["displays:mediaBaseUrl"] = "http://192.168.1.10:8080/",
            ["displays:surfaces:living_tv:entity"] = "light.living_room",
        });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(StartupErrors.Reported(error).Errors, reported => reported is { Source: "marshal.yaml", Key: "displays.surfaces.living_tv.entity" });
    }

    [Fact]
    public async Task Startup_SatelliteWithUnknownDisplay_ReportsSatellitesFile()
    {
        using var factory = new MarshalApiFactory(new());
        await File.WriteAllTextAsync(
            Path.Combine(factory.ConfigDirectory, "satellites.yaml"),
            "satellites:\n  assist_satellite.kitchen:\n    display: kitchen_tv\n",
            TestContext.Current.CancellationToken);

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        StartupError reported = Assert.Single(StartupErrors.Reported(error).Errors, entry => entry.Source == "satellites.yaml");
        Assert.Contains("satellites.assist_satellite.kitchen.display", reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Startup_BadOtlpEndpoint_ReportsKeyNotStack()
    {
        string directory = Directory.CreateTempSubdirectory("marshal-cfg-").FullName;
        try
        {
            var environment = new Hashtable
            {
                ["MARSHAL__Paths__Config"] = directory,
                ["MARSHAL__Telemetry__OtlpEndpoint"] = "not a uri",
            };

            Exception error = Assert.ThrowsAny<Exception>(() =>
            {
                using WebApplication app = MarshalApp.Create([], environment);
                ConfigurationStage.Ensure(app, environment);
            });

            StartupFailedException failure = StartupErrors.Reported(error);
            Assert.Contains(failure.Errors, reported => reported is { Source: "MARSHAL__Telemetry__OtlpEndpoint", Key: "telemetry.otlpEndpoint" });
            Assert.DoesNotContain("not a uri", failure.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Check_SavedMarshalYamlWithBadOtlp_ReportsTheKey()
    {
        IConfiguration candidate = MarshalConfiguration.FromText("telemetry:\n  otlpEndpoint: not a uri\n", new Hashtable());

        IReadOnlyList<StartupError> errors = ConfigurationStage.CheckConfiguration(candidate, new Hashtable());

        Assert.Contains(errors, reported => reported.Key == "telemetry.otlpEndpoint");
    }

    [Fact]
    public void Startup_MaxStepsNotANumber_ReportsKey()
    {
        using var factory = new MarshalApiFactory(new() { ["agent:maxSteps"] = "many" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        StartupFailedException failure = StartupErrors.Reported(error);
        Assert.Contains(failure.Errors, reported => reported is { Source: "marshal.yaml", Key: "agent.maxSteps" });
        Assert.DoesNotContain("many", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Startup_ProviderWithoutName_ReportsRequired()
    {
        var validator = new AuthOptionsValidator();
        var options = new AuthOptions { Providers = [new LoginProviderOptions { Name = null!, Type = LoginProviderOptions.LocalType }, null!] };

        ValidateOptionsResult result = validator.Validate(null, options);

        Assert.Contains("auth.providers[0].name is required.", result.Failures!);
        Assert.Contains("auth.providers[1] is required.", result.Failures!);
    }

    [Fact]
    public void Startup_MissingMarshalYaml_NamesDirectory()
    {
        using var factory = new MarshalApiFactory(new() { ["embedding:model"] = "" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        StartupError hint = Assert.Single(StartupErrors.Reported(error).Errors, reported => reported.Message.Contains("not found", StringComparison.Ordinal));
        Assert.Contains(factory.ConfigDirectory, hint.Message, StringComparison.Ordinal);
        Assert.Contains("MARSHAL__Paths__Config", hint.Message, StringComparison.Ordinal);
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public async Task Configuration_UnreadableMarshalYaml_ReportsFileNotException()
    {
        string directory = Directory.CreateTempSubdirectory("marshal-cfg-").FullName;
        string file = Path.Combine(directory, "marshal.yaml");
        await File.WriteAllTextAsync(file, "a: b\n", TestContext.Current.CancellationToken);
        File.SetUnixFileMode(file, UnixFileMode.None);
        try
        {
            StartupFailedException error = Assert.Throws<StartupFailedException>(() => new ConfigurationBuilder().AddMarshalConfiguration(directory, new Hashtable()));

            Assert.Contains(error.Errors, reported => reported.Source == "marshal.yaml");
        }
        finally
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Health_NoLoginProvider_Warns()
    {
        var warnings = new LoginProviderWarnings(Options.Create(new AuthOptions()));

        HealthCondition condition = Assert.Single(await warnings.GetConditionsAsync(TestContext.Current.CancellationToken));

        Assert.Equal("auth.no_login_provider", condition.Code);
        Assert.Equal(HealthSeverity.Warning, condition.Severity);
    }

    [Fact]
    public async Task Health_LoginProviderConfigured_DoesNotWarn()
    {
        var auth = new AuthOptions { Providers = [new LoginProviderOptions { Name = "local", Type = LoginProviderOptions.LocalType }] };

        Assert.Empty(await new LoginProviderWarnings(Options.Create(auth)).GetConditionsAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Health_NoModelForTier_Warns()
    {
        var options = new ModelRoutingOptions();
        options.Models["fast"] = new ModelOptions { Tier = ModelTier.Fast, Provider = "ollama", Model = "q" };

        IReadOnlyList<HealthCondition> conditions = await new ModelWarnings(Options.Create(options)).GetConditionsAsync(TestContext.Current.CancellationToken);

        HealthCondition condition = Assert.Single(conditions);
        Assert.Equal("models.tier_missing", condition.Code);
        Assert.Equal("models:Standard", condition.Component);
    }
}
