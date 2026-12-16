using Marshal.Abstractions.Tokens;

namespace Marshal.Abstractions.Tests.Tokens;

public sealed class ScopeCatalogTests
{
    [Fact]
    public void EveryScopeIsInAtMostOneGroup()
    {
        string[] grouped = [.. ScopeCatalog.Groups.SelectMany(group => group.Scopes)];

        Assert.Equal(grouped.Length, grouped.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void EveryKnownScopeIsInTheCatalog_AndTheCatalogHoldsNothingElse()
    {
        HashSet<string> catalog = [.. ScopeCatalog.Standalone, .. ScopeCatalog.Groups.SelectMany(group => group.Scopes)];

        Assert.True(catalog.SetEquals(ApiScopes.All));
        Assert.Empty(ScopeCatalog.Standalone.Intersect(ScopeCatalog.Groups.SelectMany(group => group.Scopes)));
    }

    [Fact]
    public void NoGroupOrPresetContainsAdmin()
    {
        Assert.DoesNotContain(ApiScopes.Admin, ScopeCatalog.Groups.SelectMany(group => group.Scopes));
        Assert.DoesNotContain(ApiScopes.Admin, ScopeCatalog.Presets.SelectMany(preset => preset.Scopes));
        Assert.Contains(ApiScopes.Admin, ScopeCatalog.Standalone);
    }

    [Fact]
    public void PresetScopesAreKnownScopes()
    {
        Assert.All(ScopeCatalog.Presets.SelectMany(preset => preset.Scopes), scope => Assert.Contains(scope, ApiScopes.All));
    }

    [Fact]
    public void GroupsHaveTheSpecifiedScopes()
    {
        Assert.Equal([ApiScopes.StatsCost, ApiScopes.StatsAttention, ApiScopes.StatsTasks, ApiScopes.StatsSchedule], Group("stats"));
        Assert.Equal([ApiScopes.TasksRead, ApiScopes.TasksWrite], Group("tasks"));
        Assert.Equal([ApiScopes.McpRead, ApiScopes.McpWrite], Group("mcp"));
        Assert.Equal([ApiScopes.HooksUptimeKuma, ApiScopes.HooksProxmox, ApiScopes.HooksSeerr], Group("hooks"));
    }

    [Fact]
    public void Expand_GroupAndPreset_GiveIndividualScopes()
    {
        Assert.Equal(["stats:cost", "stats:attention", "stats:tasks", "stats:schedule"], ScopeCatalog.Expand(["stats"]));
        Assert.Equal(
            ["conversation:write", "aitasks:write", "stats:cost", "stats:attention", "stats:tasks", "stats:schedule"],
            ScopeCatalog.Expand(["home-assistant"]));
    }

    [Fact]
    public void Expand_MixedNames_KeepsOrderAndDropsDuplicates()
    {
        Assert.Equal(["tasks:read", "stats:cost", "stats:attention", "stats:tasks", "stats:schedule", "mcp:read"],
            ScopeCatalog.Expand(["tasks:read", "stats", "stats:cost", "mcp:read"]));
    }

    [Fact]
    public void Expand_UnknownName_IsKeptForTheTokenServiceToReject()
    {
        Assert.Equal(["root"], ScopeCatalog.Expand(["root"]));
    }

    private static IReadOnlyList<string> Group(string name) => ScopeCatalog.Groups.Single(group => group.Name == name).Scopes;
}
