using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Tools;
using Marshal.Core.Configuration;
using Marshal.Core.Guard;
using Marshal.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace Marshal.Integrations.HomeAssistant.Tests;

public sealed class HaTargetResolverTests
{
    private readonly FixtureCache _cache = new();

    [Theory]
    [InlineData("Bed Light")]
    [InlineData("bed light")]
    [InlineData("Nachtlicht")]
    public async Task Name_EntityNameOrAlias_ResolvesEntity(string name)
    {
        IReadOnlyList<RiskTarget> targets = await ResolveAsync("intent__HassTurnOn", new { name });

        RiskTarget target = Assert.Single(targets);
        Assert.Equal("light.bed_light", target.Id);
        Assert.Equal("light", target.Attributes["domain"]);
    }

    [Theory]
    [InlineData("Hall")]
    [InlineData("flur")]
    [InlineData("hall")]
    public async Task Area_ExpandsToEveryExposedEntityInIt(string area)
    {
        IReadOnlyList<RiskTarget> targets = await ResolveAsync("intent__HassTurnOff", new { area });

        Assert.Equal(
            ["cover.garage_door", "light.ceiling_lights", "light.entrance_color_white_lights", "lock.hall_door"],
            targets.Select(target => target.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AreaAndDomain_OnlyThatDomain()
    {
        IReadOnlyList<RiskTarget> targets = await ResolveAsync("intent__HassTurnOff", new { area = "Hall", domain = new[] { "light" } });

        Assert.Equal(["light.ceiling_lights", "light.entrance_color_white_lights"], targets.Select(target => target.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Floor_ExpandsToItsAreas()
    {
        IReadOnlyList<RiskTarget> targets = await ResolveAsync("intent__HassTurnOff", new { floor = "Obergeschoss", domain = new[] { "light" } });

        Assert.Equal("light.bed_light", Assert.Single(targets).Id);
    }

    [Fact]
    public async Task DomainOnly_EveryExposedEntityOfTheDomain()
    {
        IReadOnlyList<RiskTarget> targets = await ResolveAsync("intent__HassTurnOff", new { domain = "lock" });

        Assert.Equal("lock.hall_door", Assert.Single(targets).Id);
    }

    [Fact]
    public async Task DeviceClass_FiltersAndIsReported()
    {
        IReadOnlyList<RiskTarget> targets = await ResolveAsync("intent__HassTurnOff", new { domain = new[] { "cover" }, device_class = new[] { "garage" } });

        RiskTarget target = Assert.Single(targets);
        Assert.Equal("cover.garage_door", target.Id);
        Assert.Equal("garage", target.Attributes["deviceClass"]);
    }

    [Theory]
    [InlineData("""{"name":"Front Door"}""")]
    [InlineData("""{"name":"Does Not Exist"}""")]
    [InlineData("""{"area":"Garden"}""")]
    [InlineData("""{"floor":"Attic"}""")]
    [InlineData("""{"area":"Bedroom","domain":["lock"]}""")]
    [InlineData("""{"name":42}""")]
    public async Task Unresolvable_IsFailure(string arguments)
    {
        Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache).ResolveAsync(new ToolId("ha", "intent__HassTurnOn"), JsonDocument.Parse(arguments).RootElement, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task CacheNotReady_IsFailure()
    {
        _cache.Current = null;

        Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache).ResolveAsync(new ToolId("ha", "intent__HassTurnOn"), JsonSerializer.SerializeToElement(new { name = "Bed Light" }), TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task NoTargetArguments_SingleUntargetedTarget()
    {
        IReadOnlyList<RiskTarget> targets = await ResolveAsync("homeassistant__GetLiveContext", new { });

        Assert.Empty(Assert.Single(targets).Attributes);
    }

    [Theory]
    [InlineData("intent__HassTurnOff", """{"area":"Hall"}""", RiskTier.Confirm)]
    [InlineData("intent__HassTurnOff", """{"area":"Hall","domain":["light"]}""", RiskTier.Safe)]
    [InlineData("intent__HassTurnOn", """{"name":"Nachtlicht"}""", RiskTier.Safe)]
    [InlineData("intent__HassTurnOff", """{"name":"Garage Door"}""", RiskTier.Confirm)]
    [InlineData("intent__HassSetPosition", """{"name":"Kitchen Window","position":50}""", RiskTier.Safe)]
    [InlineData("homeassistant__GetLiveContext", "{}", RiskTier.Safe)]
    [InlineData("intent__HassTurnOn", """{"name":"Front Door"}""", RiskTier.Confirm)]
    public async Task DefaultRiskRules_WithResolver(string tool, string arguments, RiskTier expected)
    {
        using var rules = YamlConfigFile.Load<RiskRulesFile>(Path.Combine(AppContext.BaseDirectory, "risk.yaml"), new ConfigSecretScanner(), RiskRulesFile.Validate, NullLogger.Instance, watch: false);
        var engine = new RuleBasedRiskEngine(rules, [new HaTargetResolver(_cache)]);
        var registered = new RegisteredTool(new FakeTool($"ha.{tool}"), $"ha_{tool}", "ha", IsBuiltIn: false);

        RiskAssessment assessment = await engine.AssessAsync(registered, JsonDocument.Parse(arguments).RootElement, TestContext.Current.CancellationToken);

        Assert.Equal(expected, assessment.Tier);
    }

    [Theory]
    [InlineData("homeassistant__call_action", """{"action":"lock.unlock","target":{"entity_id":"lock.front_door"}}""")]
    [InlineData("homeassistant__call_action", """{"action":"light.turn_on"}""")]
    [InlineData("homeassistant__call_action", """{"action":"light.turn_on","target":{"area_id":"hall"}}""")]
    [InlineData("intent__HassTurnOn", """{"entity_id":"lock.front_door"}""")]
    [InlineData("intent__HassTurnOn", """{"device_id":"abc"}""")]
    [InlineData("intent__HassTurnOn", """{"area_id":"hall"}""")]
    [InlineData("intent__HassTurnOn", """{"floor_id":"ground"}""")]
    [InlineData("intent__HassTurnOn", """{"label_id":"night"}""")]
    [InlineData("intent__HassTurnOn", """{"target":{"entity_id":"lock.front_door"}}""")]
    [InlineData("intent__HassTurnOn", """{"service":"lock.unlock"}""")]
    [InlineData("intent__HassTurnOn", """{"action":"lock.unlock"}""")]
    [InlineData("intent__HassTurnOn", """{"name":"Bed Light","entity_id":"lock.front_door"}""")]
    [InlineData("config__update_entity_settings", """{"entity_id":"lock.front_door","name":"x"}""")]
    public async Task UnknownTargetForm_IsUnresolved_InBothModes(string tool, string arguments)
    {
        foreach (IHaMcpAccess? access in new IHaMcpAccess?[] { null, new FixedAccess(ExposedOnly: true), new FixedAccess(ExposedOnly: false) })
        {
            Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache, access).ResolveAsync(new ToolId("ha", tool), JsonDocument.Parse(arguments).RootElement, TestContext.Current.CancellationToken);

            Assert.True(result.IsFailure, $"{tool} {arguments}");
        }
    }

    [Theory]
    [InlineData("script__say_hello")]
    [InlineData("intent__HassCancelAllTimers")]
    [InlineData("automation__list_automations")]
    [InlineData("config__get_core_config")]
    [InlineData("config__delete_area")]
    [InlineData("homeassistant__call_action")]
    public async Task WithoutTarget_ThroughTheMainAddress_IsUnresolved(string tool)
    {
        foreach (IHaMcpAccess? access in new IHaMcpAccess?[] { null, new FixedAccess(ExposedOnly: false) })
        {
            Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache, access).ResolveAsync(new ToolId("ha", tool), JsonSerializer.SerializeToElement(new { }), TestContext.Current.CancellationToken);

            Assert.True(result.IsFailure, tool);
        }
    }

    [Theory]
    [InlineData("homeassistant__GetLiveContext")]
    [InlineData("llm__GetDateTime")]
    [InlineData("todo__get_items")]
    public async Task ReadOnlyTools_WithoutTarget_StayUntargeted_InBothModes(string tool)
    {
        foreach (IHaMcpAccess? access in new IHaMcpAccess?[] { null, new FixedAccess(ExposedOnly: true), new FixedAccess(ExposedOnly: false) })
        {
            Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache, access).ResolveAsync(new ToolId("ha", tool), JsonSerializer.SerializeToElement(new { }), TestContext.Current.CancellationToken);

            Assert.Empty(Assert.Single(result.Value).Attributes);
        }
    }

    [Theory]
    [InlineData("script__say_hello")]
    [InlineData("intent__HassCancelAllTimers")]
    public async Task WithoutTarget_ThroughTheExposedOnlyAddress_StaysUntargeted(string tool)
    {
        Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache, new FixedAccess(ExposedOnly: true)).ResolveAsync(new ToolId("ha", tool), JsonSerializer.SerializeToElement(new { }), TestContext.Current.CancellationToken);

        Assert.Empty(Assert.Single(result.Value).Attributes);
    }

    [Theory]
    [InlineData("homeassistant__call_action", """{"action":"lock.unlock","target":{"entity_id":"lock.front_door"},"data":{}}""", true)]
    [InlineData("homeassistant__call_action", """{"action":"lock.unlock","target":{"entity_id":"lock.front_door"},"data":{}}""", false)]
    [InlineData("config__remove_entity", """{"entity_id":"light.bed_light"}""", true)]
    [InlineData("script__say_hello", "{}", false)]
    public async Task DefaultRiskRules_UnknownCallsNeedConfirmation(string tool, string arguments, bool exposedOnly)
    {
        using var rules = YamlConfigFile.Load<RiskRulesFile>(Path.Combine(AppContext.BaseDirectory, "risk.yaml"), new ConfigSecretScanner(), RiskRulesFile.Validate, NullLogger.Instance, watch: false);
        var engine = new RuleBasedRiskEngine(rules, [new HaTargetResolver(_cache, new FixedAccess(exposedOnly))]);
        var registered = new RegisteredTool(new FakeTool($"ha.{tool}"), $"ha_{tool}", "ha", IsBuiltIn: false);

        RiskAssessment assessment = await engine.AssessAsync(registered, JsonDocument.Parse(arguments).RootElement, TestContext.Current.CancellationToken);

        Assert.Equal(RiskTier.Confirm, assessment.Tier);
        Assert.Contains(ConfirmationReasonCode.UnresolvedTarget, assessment.Reasons);
    }

    [Fact]
    public async Task DefaultRiskRules_ExposedScriptRunsWithoutAskingThroughTheExposedOnlyAddress()
    {
        using var rules = YamlConfigFile.Load<RiskRulesFile>(Path.Combine(AppContext.BaseDirectory, "risk.yaml"), new ConfigSecretScanner(), RiskRulesFile.Validate, NullLogger.Instance, watch: false);
        var engine = new RuleBasedRiskEngine(rules, [new HaTargetResolver(_cache, new FixedAccess(ExposedOnly: true))]);
        var registered = new RegisteredTool(new FakeTool("ha.script__say_hello"), "ha_script__say_hello", "ha", IsBuiltIn: false);

        RiskAssessment assessment = await engine.AssessAsync(registered, JsonDocument.Parse("{}").RootElement, TestContext.Current.CancellationToken);

        Assert.Equal(RiskTier.Safe, assessment.Tier);
    }

    [Theory]
    [InlineData("config__delete_area", """{"area":"Hall"}""")]
    [InlineData("config__update_area", """{"name":"Bed Light"}""")]
    [InlineData("automation__remove_automation", """{"name":"Bed Light"}""")]
    [InlineData("automation__update_automation", """{"area":"Bedroom","domain":["light"]}""")]
    [InlineData("script__delete_script", """{"name":"Bed Light"}""")]
    [InlineData("repairs__ignore_issue", """{"domain":"light"}""")]
    [InlineData("vacuum__HassVacuumStart", """{"name":"Bed Light"}""")]
    public async Task TargetArguments_OnNonIntentTools_ThroughTheMainAddress_AreUnresolved(string tool, string arguments)
    {
        foreach (IHaMcpAccess? access in new IHaMcpAccess?[] { null, new FixedAccess(ExposedOnly: false) })
        {
            Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache, access).ResolveAsync(new ToolId("ha", tool), JsonDocument.Parse(arguments).RootElement, TestContext.Current.CancellationToken);

            Assert.True(result.IsFailure, tool);
        }
    }

    [Theory]
    [InlineData("intent__HassTurnOn", """{"name":"Bed Light"}""")]
    [InlineData("intent__HassLightSet", """{"area":"Bedroom","domain":["light"]}""")]
    public async Task TargetArguments_OnIntentTools_ThroughTheMainAddress_AreResolved(string tool, string arguments)
    {
        foreach (IHaMcpAccess? access in new IHaMcpAccess?[] { null, new FixedAccess(ExposedOnly: false) })
        {
            Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache, access).ResolveAsync(new ToolId("ha", tool), JsonDocument.Parse(arguments).RootElement, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess, tool);
        }
    }

    [Theory]
    [InlineData("script__say_hello", """{"name":"Bed Light"}""")]
    [InlineData("vacuum__HassVacuumStart", """{"name":"Bed Light"}""")]
    public async Task TargetArguments_OnOtherTools_ThroughTheExposedOnlyAddress_AreResolved(string tool, string arguments)
    {
        Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache, new FixedAccess(ExposedOnly: true)).ResolveAsync(new ToolId("ha", tool), JsonDocument.Parse(arguments).RootElement, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, tool);
    }

    [Fact]
    public async Task DefaultRiskRules_AdminToolWithAnExposedLightName_NeedsConfirmationThroughTheMainAddress()
    {
        using var rules = YamlConfigFile.Load<RiskRulesFile>(Path.Combine(AppContext.BaseDirectory, "risk.yaml"), new ConfigSecretScanner(), RiskRulesFile.Validate, NullLogger.Instance, watch: false);
        var engine = new RuleBasedRiskEngine(rules, [new HaTargetResolver(_cache, new FixedAccess(ExposedOnly: false))]);
        var registered = new RegisteredTool(new FakeTool("ha.config__delete_area"), "ha_config__delete_area", "ha", IsBuiltIn: false);

        RiskAssessment assessment = await engine.AssessAsync(registered, JsonDocument.Parse("""{"name":"Bed Light"}""").RootElement, TestContext.Current.CancellationToken);

        Assert.Equal(RiskTier.Confirm, assessment.Tier);
    }

    private sealed record FixedAccess(bool ExposedOnly) : IHaMcpAccess;

    private async Task<IReadOnlyList<RiskTarget>> ResolveAsync(string tool, object arguments)
    {
        Result<IReadOnlyList<RiskTarget>> result = await new HaTargetResolver(_cache).ResolveAsync(new ToolId("ha", tool), JsonSerializer.SerializeToElement(arguments), TestContext.Current.CancellationToken);
        return result.Value;
    }
}
