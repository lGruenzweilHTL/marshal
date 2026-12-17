using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Satellites;
using Marshal.Abstractions.Skills;
using Marshal.Abstractions.Tools;
using Marshal.Core.Guard;
using Marshal.Core.Tools;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Http;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Marshal.Plugins.Tests.Http;
using Marshal.Testing;
using Microsoft.Extensions.Options;

namespace Marshal.Plugins.Tests.Catalog;

public sealed class PluginToolTests
{
    private const string Tools = """
        apiVersion: 1
        id: sunshade
        name: Sunshade
        version: 1.0.0
        description: Sunshades and awnings
        connections:
          api: { auth: { type: header, name: X-Key, format: "{secret}" } }
        settings:
          maxWind: { type: number, default: 40, description: Wind speed }
        tools:
          status:
            description: Position of every sunshade.
            parameters: { type: object, properties: { name: { type: string } } }
            tier: safe
            trustedOutput: true
            fillers: { de: "Ich schaue nach.", en: "Let me check." }
          set:
            description: Moves one sunshade.
            parameters: { type: object, properties: {} }
            methods: [GET, POST]
        """;

    private const string Script = """
        export function status(args, marshal) { return [args.name, marshal.settings.maxWind, marshal.language, marshal.timeZone, marshal.http.get('api', 'shades').json().ok]; }
        export function set() { return 'moved'; }
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tools_OnlyWhileActive()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        using var sources = new Sources(fixture);
        var registry = new ToolRegistry([], [sources.Provider]);

        Assert.Empty((await registry.RefreshAsync(Ct)).Tools);

        await fixture.DecideAsync();
        Assert.Equal(["sunshade.status"], (await registry.RefreshAsync(Ct)).Tools.Select(tool => tool.Id.ToString()));

        await fixture.DecideAsync(approve: false);
        Assert.Empty((await registry.RefreshAsync(Ct)).Tools);
    }

    [Fact]
    public async Task Descriptors_FollowTheManifest()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade(Tools, Script).StartAsync();
        await fixture.DecideAsync();
        Configure(fixture, new Uri("http://shades.lan/"));
        await fixture.Catalog.WhenIdleAsync();
        using var sources = new Sources(fixture);

        ToolSnapshot snapshot = await new ToolRegistry([], [sources.Provider]).RefreshAsync(Ct);

        RegisteredTool status = snapshot.FindByModelName("sunshade_status")!;
        RegisteredTool set = snapshot.FindByModelName("sunshade_set")!;
        Assert.Equal((RiskTier.Safe, false, false, "plugin:sunshade", false, true), (status.Descriptor.DefaultTier, status.Descriptor.UntrustedOutput, status.Descriptor.Persists, status.Source, status.IsBuiltIn, status.TrustsDeclaredTiers));
        Assert.Equal((RiskTier.Confirm, true, true, "plugin:sunshade"), (set.Descriptor.DefaultTier, set.Descriptor.UntrustedOutput, set.Descriptor.Persists, set.Descriptor.TaintKind));
        Assert.Equal("Ich schaue nach.", status.Descriptor.Fillers["de"]);
        Assert.Equal("string", status.Descriptor.ParametersSchema.GetProperty("properties").GetProperty("name").GetProperty("type").GetString());
        Assert.Equal(new ToolNamespace("sunshade", "Sunshades and awnings"), Assert.Single(snapshot.Namespaces));
    }

    [Theory]
    [InlineData(false, false, "sunshade_set", GuardOutcome.Allow)]
    [InlineData(false, true, "sunshade_set", GuardOutcome.RequireConfirmation)]
    [InlineData(false, true, "sunshade_status", GuardOutcome.Allow)]
    [InlineData(true, false, "sunshade_status", GuardOutcome.Deny)]
    public async Task Guard_TreatsPluginToolsLikeBuiltInOnes(bool forbidden, bool tainted, string tool, GuardOutcome expected)
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade(Tools.Replace("methods:", "tier: safe\n    methods:", StringComparison.Ordinal), Script).StartAsync();
        Configure(fixture, new Uri("http://shades.lan/"));
        await fixture.Catalog.WhenIdleAsync();
        await fixture.DecideAsync();
        using var sources = new Sources(fixture);
        var registry = new ToolRegistry([], [sources.Provider]);
        await registry.RefreshAsync(Ct);
        var engine = new RuleBasedRiskEngine(new Rules(forbidden), []);
        var satellites = new NoSatellites();
        var guard = new ToolCallGuard(registry, new ToolVisibilityFilter(registry, engine, satellites, new FakeTemplateCatalog()), engine, satellites);
        MarshalExecutionContext context = TestExecutionContext.Text();
        if (tainted)
            context.Taint.Mark("plugin:sunshade", 1);

        GuardVerdict verdict = await guard.EvaluateAsync(new GuardRequest(tool, JsonSerializer.SerializeToElement(new { }), context, new HashSet<string> { tool }), Ct);

        Assert.Equal(expected, verdict.Outcome);
    }

    [Fact]
    public async Task BundledPlugin_MayUseAReservedNamespace()
    {
        using var fixture = new CatalogFixture();
        fixture.Bundled.Plugins["proxmox"] = new()
        {
            ["plugin.yaml"] = CatalogFixture.Manifest.Replace("sunshade", "proxmox", StringComparison.Ordinal) + "\nnamespace: infra\n",
            ["plugin.js"] = CatalogFixture.Script,
        };
        await fixture.StartAsync();
        using var sources = new Sources(fixture);

        ToolSnapshot snapshot = await new ToolRegistry([], [sources.Provider]).RefreshAsync(Ct);

        Assert.Empty(snapshot.Errors);
        Assert.Equal(("infra.status", true), (snapshot.Tools.Single().Id.ToString(), snapshot.Tools.Single().IsBuiltIn));
    }

    [Fact]
    public async Task NamespaceOfAnMcpServer_StaysWithTheServer()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();
        using var sources = new Sources(fixture);
        var mcp = new FakeToolSourceProvider();
        mcp.Sources.Add(new FakeToolSource("shades-server", false, FakeTool.Safe("sunshade.move")));

        ToolSnapshot snapshot = await new ToolRegistry([], [mcp, sources.Provider]).RefreshAsync(Ct);

        Assert.Equal("sunshade.move", snapshot.Tools.Single().Id.ToString());
        Assert.Equal("plugin:sunshade", snapshot.Errors.Single().Source);
    }

    [Fact]
    public async Task Invoke_RunsTheScriptWithSettingsUserAndHttp()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade(Tools, Script).StartAsync();
        await fixture.DecideAsync();
        Configure(fixture, server.Url);
        await fixture.Catalog.WhenIdleAsync();
        using var sources = new Sources(fixture);
        ToolSnapshot snapshot = await new ToolRegistry([], [sources.Provider]).RefreshAsync(Ct);

        Result<ToolOutput> result = await snapshot.FindByModelName("sunshade_status")!.Tool.InvokeAsync(
            new ToolInvocation(JsonSerializer.SerializeToElement(new { name = "west" }), TestExecutionContext.Text(language: "de")), Ct);

        Assert.Equal("""["west",40,"de","Europe/Vienna",true]""", result.Value.Content);
        Assert.Equal("geheim", Assert.Single(server.Requests).Headers["X-Key"]);
    }

    [Fact]
    public async Task Summary_ShowsToolAndArgumentsAndRunsNothing()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();
        using var sources = new Sources(fixture);
        ITool tool = (await new ToolRegistry([], [sources.Provider]).RefreshAsync(Ct)).Tools.Single().Tool;

        Assert.Equal("""sunshade.status {"position":40}""", tool.Summarize(JsonSerializer.SerializeToElement(new { position = 40 }), "en"));
    }

    [Fact]
    public async Task Skills_OnlyWhileActive()
    {
        using CatalogFixture fixture = new CatalogFixture().WithSunshade();
        fixture.Folder.Plugins["sunshade"]["skills/shade-advice/SKILL.md"] = "---\nname: shade-advice\ndescription: When to close.\n---\nAt noon.\n";
        await fixture.StartAsync();
        var skills = new PluginSkillSource(fixture.Catalog);

        Assert.Empty(skills.Skills);

        await fixture.DecideAsync();
        SourcedSkill skill = Assert.Single(skills.Skills);
        Assert.Equal(("shade-advice", "plugins/sunshade/skills/shade-advice/SKILL.md"), (skill.Skill.Name, skill.File));

        fixture.Settings.Set("sunshade", enabled: false);
        await fixture.Catalog.WhenIdleAsync();
        Assert.Empty(skills.Skills);
    }

    private static void Configure(CatalogFixture fixture, Uri url) =>
        fixture.Settings.Set("sunshade", connections: new() { ["api"] = new PluginConnectionEntry { Url = url.ToString(), AuthSecret = "shade_token" } });

    private sealed class Rules(bool forbidden) : IOptionsMonitor<RiskRulesFile>
    {
        public RiskRulesFile CurrentValue { get; } = new() { Risk = forbidden ? [new RiskRuleEntry { Match = new() { ["tool"] = "sunshade.*" }, Tier = "forbidden" }] : [] };

        public RiskRulesFile Get(string? name) => CurrentValue;

        public IDisposable? OnChange(Action<RiskRulesFile, string?> listener) => null;
    }

    private sealed class NoSatellites : ISatelliteContextProvider
    {
        public SatelliteProfile GetProfile(string? satelliteId) => SatelliteProfile.Default;

        public Task<SatelliteContext> GetContextAsync(MarshalExecutionContext context, CancellationToken cancellationToken) =>
            Task.FromResult(new SatelliteContext(null, SatelliteProfile.Default, null, null));
    }

    private sealed class Sources : IDisposable
    {
        private readonly PluginHttpConnector _http = new(PluginLimits.Default, new FakeSecretStore { Values = { ["shade_token"] = "geheim" } }, TimeProvider.System, new ListLogger<PluginHttpConnector>());

        public Sources(CatalogFixture fixture) => Provider = new PluginToolSources(fixture.Catalog, fixture.Host, _http, new CatalogFixture.Profiles("en"));

        public PluginToolSources Provider { get; }

        public void Dispose() => _http.Dispose();
    }
}
