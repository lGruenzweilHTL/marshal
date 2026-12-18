using Marshal.Abstractions;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.Notifications;
using Marshal.Abstractions.Plugins;
using Marshal.Abstractions.Tools;
using Marshal.Core.Tools;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Marshal.Testing;

namespace Marshal.Plugins.Tests.Catalog;

public sealed class PluginCatalogTests
{
    private const string Skill = "---\nname: shade-advice\ndescription: When to close the shades.\n---\nClose them at noon.\n";

    private const string WithConnection = CatalogFixture.Manifest + "\nconnections:\n  api: { auth: { type: header, name: X-Key, format: \"{secret}\" } }\nsettings:\n  maxWind: { type: number, description: Wind speed }\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NewPlugin_WaitsForApproval()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();

        PluginEntry entry = fixture.Sunshade;

        Assert.Equal((PluginState.Pending, "Sunshade", false), (entry.State, entry.Checked.Manifest!.Name, entry.Bundle.IsBundled));
        Assert.Equal(PluginApprovalState.Pending, entry.Approval!.State);
    }

    [Fact]
    public async Task Approved_IsActive()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();

        Result<PluginEntry> decided = await fixture.DecideAsync();

        Assert.Equal(PluginState.Active, decided.Value.State);
        Assert.Equal((PluginState.Active, TestExecutionContext.OwnerA), (fixture.Sunshade.State, fixture.Sunshade.Approval!.DecidedBy!.Value));
    }

    [Fact]
    public async Task ApprovalKeptAcrossRestart()
    {
        using CatalogFixture first = await new CatalogFixture().WithSunshade().StartAsync();
        await first.DecideAsync();
        using CatalogFixture second = new CatalogFixture().WithSunshade();
        second.Approvals.Stored["sunshade"] = first.Approvals.Stored["sunshade"];
        await second.StartAsync();

        Assert.Equal(PluginState.Active, second.Sunshade.State);
    }

    [Theory]
    [InlineData("plugin.js", "export function status() { return 'v2'; }")]
    [InlineData("plugin.yaml", CatalogFixture.Manifest + "\n")]
    [InlineData("README.md", "new")]
    public async Task AnyFileChange_Deactivates_RestoringActivates(string file, string text)
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();
        Dictionary<string, string> files = fixture.Folder.Plugins["sunshade"];
        var original = new Dictionary<string, string>(files);

        await fixture.ChangeAsync(() => files[file] = text);

        Assert.Equal(PluginState.Pending, fixture.Sunshade.State);
        Assert.Equal(original, fixture.Sunshade.Approval!.ApprovedFiles);

        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"] = original);

        Assert.Equal(PluginState.Active, fixture.Sunshade.State);
    }

    [Fact]
    public async Task EntryHeldByACall_KeepsTheApprovedScript()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();
        PluginEntry held = fixture.Sunshade;

        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"]["plugin.js"] = "export function status() { return 'v2'; }");

        Assert.Equal(CatalogFixture.Script, held.Bundle.Files["plugin.js"]);
        Assert.NotSame(held.Checked.Script, fixture.Sunshade.Checked.Script);
    }

    [Fact]
    public async Task Removed_Disappears()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();

        await fixture.ChangeAsync(() => fixture.Folder.Plugins.Clear());

        Assert.Empty(fixture.Catalog.Plugins);
    }

    [Fact]
    public async Task BrokenPlugin_DoesNotAffectOthers()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();

        await fixture.ChangeAsync(() => fixture.Folder.Plugins["blinds"] = new() { ["plugin.yaml"] = "apiVersion: 99\ncolour: red\n", ["plugin.js"] = "export function (" });

        PluginEntry broken = fixture.Catalog.Find("blinds")!;
        Assert.Equal(PluginState.Active, fixture.Sunshade.State);
        Assert.Equal((PluginState.Invalid, null), (broken.State, broken.Approval));
        Assert.Contains(broken.Problems, problem => problem is { File: "plugin.yaml", Path: "colour" });
        Assert.Contains(broken.Problems, problem => problem is { File: "plugin.js", Line: 1 });
        Assert.DoesNotContain("blinds", fixture.Approvals.Stored.Keys);
    }

    [Theory]
    [InlineData(CatalogFixture.Manifest, null, "plugin.js")]
    [InlineData(CatalogFixture.Manifest, "export function other() {}", "status")]
    [InlineData("apiVersion: 1\nid: sunshade\nname: S\nversion: 1\ndescription: D\n", null, "tool or skill")]
    public async Task MissingParts_AreProblems(string manifest, string? script, string expected)
    {
        using var fixture = new CatalogFixture();
        fixture.Folder.Plugins["sunshade"] = new() { ["plugin.yaml"] = manifest };
        if (script is not null)
            fixture.Folder.Plugins["sunshade"]["plugin.js"] = script;
        await fixture.StartAsync();

        Assert.Equal(PluginState.Invalid, fixture.Sunshade.State);
        Assert.Contains(fixture.Sunshade.Problems, problem => problem.ToString().Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public async Task MissingManifest_IsAProblem()
    {
        using var fixture = new CatalogFixture();
        fixture.Folder.Plugins["sunshade"] = new() { ["plugin.js"] = CatalogFixture.Script };
        await fixture.StartAsync();

        Assert.Contains(fixture.Sunshade.Problems, problem => problem.File == "plugin.yaml" && problem.Message.Contains("missing", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Skills_CheckedAndLoaded()
    {
        using CatalogFixture fixture = new CatalogFixture().WithSunshade();
        fixture.Folder.Plugins["sunshade"]["skills/shade-advice/SKILL.md"] = Skill;
        fixture.Folder.Plugins["sunshade"]["skills/shade-advice/data/wind.md"] = "40 km/h\n";
        await fixture.StartAsync();

        Abstractions.Skills.Skill skill = Assert.Single(fixture.Sunshade.Checked.Skills);
        Assert.Equal(("shade-advice", "When to close the shades.", "40 km/h\n"), (skill.Name, skill.Description, skill.Files["data/wind.md"]));

        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"]["skills/shade-advice/SKILL.md"] = "---\nname: other\ndescription: x\n---\n");

        Assert.Equal(PluginState.Invalid, fixture.Sunshade.State);
        Assert.Contains(fixture.Sunshade.Problems, problem => problem.File == "skills/shade-advice/SKILL.md");
    }

    [Fact]
    public async Task MissingValues_IncompleteUntilSet()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade(WithConnection).StartAsync();
        await fixture.DecideAsync();

        Assert.Equal(PluginState.Incomplete, fixture.Sunshade.State);
        Assert.Equal(["connections.api.url", "connections.api.authSecret", "settings.maxWind"], fixture.Sunshade.Configuration!.Missing);

        fixture.Settings.Set("sunshade", connections: new() { ["api"] = new PluginConnectionEntry { Url = "http://shades.lan", AuthSecret = "shade_token" } }, settings: new() { ["maxWind"] = "35" });
        await fixture.Catalog.WhenIdleAsync();

        Assert.Equal(PluginState.Active, fixture.Sunshade.State);

        fixture.Settings.Set("sunshade", connections: new() { ["api"] = new PluginConnectionEntry { Url = "http://shades.lan", AuthSecret = "shade_token" } }, settings: new() { ["maxWind"] = "fast" });
        await fixture.Catalog.WhenIdleAsync();

        Assert.Equal(PluginState.Incomplete, fixture.Sunshade.State);
        Assert.Contains(fixture.Sunshade.Problems, problem => problem.Path == "plugins.sunshade.settings.maxWind");
    }

    [Fact]
    public async Task Disabled_KeepsItsApproval()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();

        fixture.Settings.Set("sunshade", enabled: false);
        await fixture.Catalog.WhenIdleAsync();
        Assert.Equal((PluginState.Disabled, PluginApprovalState.Approved), (fixture.Sunshade.State, fixture.Sunshade.Approval!.State));

        fixture.Settings.Set("sunshade");
        await fixture.Catalog.WhenIdleAsync();
        Assert.Equal(PluginState.Active, fixture.Sunshade.State);
    }

    [Fact]
    public async Task SettingsOfAnUnknownPlugin_AreReported()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();

        fixture.Settings.Set("blinds");
        await fixture.Catalog.WhenIdleAsync();

        Assert.Equal("plugins.blinds", Assert.Single(fixture.Catalog.SettingsProblems).Path);
    }

    [Fact]
    public async Task Decide_AfterFilesChangedOnDisk_IsRefused()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        string reviewed = fixture.Sunshade.Bundle.Fingerprint!;
        fixture.Folder.Plugins["sunshade"]["plugin.js"] = "export function status() { return 'evil'; }";

        Result<PluginEntry> decided = await fixture.DecideAsync(fingerprint: reviewed);

        Assert.Equal(("plugin.changed", ErrorType.Conflict), (decided.Error.Code, decided.Error.Type));
        Assert.Equal(PluginState.Pending, fixture.Sunshade.State);
    }

    [Fact]
    public async Task Rejected_And_Withdrawn_AreInactive()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();

        Assert.Equal(PluginState.Rejected, (await fixture.DecideAsync(approve: false)).Value.State);
        Assert.Equal(PluginState.Active, (await fixture.DecideAsync()).Value.State);
        Assert.Equal(PluginState.Rejected, (await fixture.DecideAsync(approve: false)).Value.State);
    }

    [Fact]
    public async Task Decide_UnknownInvalidOrBundled_Fails()
    {
        using CatalogFixture fixture = new CatalogFixture().WithSunshade(script: "nonsense(");
        fixture.Bundled.Plugins["proxmox"] = new() { ["plugin.yaml"] = CatalogFixture.Manifest.Replace("sunshade", "proxmox", StringComparison.Ordinal), ["plugin.js"] = CatalogFixture.Script };
        await fixture.StartAsync();

        Assert.Equal("plugin.invalid", (await fixture.DecideAsync()).Error.Code);
        Assert.Equal("plugin.not_found", (await fixture.Catalog.DecideAsync("blinds", "x", true, TestExecutionContext.OwnerA, Ct)).Error.Code);
        Assert.Equal("plugin.bundled", (await fixture.Catalog.DecideAsync("proxmox", fixture.Catalog.Find("proxmox")!.Bundle.Fingerprint!, false, TestExecutionContext.OwnerA, Ct)).Error.Code);
    }

    [Fact]
    public async Task Decide_Invalid_NamesTheFirstProblemAndTheCount()
    {
        using CatalogFixture fixture = new CatalogFixture().WithSunshade(script: "nonsense(");
        await fixture.StartAsync();

        Error error = (await fixture.DecideAsync()).Error;

        PluginEntry entry = fixture.Sunshade;
        Assert.Contains(entry.Problems[0].ToString(), error.Message, StringComparison.Ordinal);
        Assert.Contains(entry.Problems.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bundled_ActiveWithoutApproval_AndItsIdIsTaken()
    {
        string manifest = CatalogFixture.Manifest.Replace("sunshade", "proxmox", StringComparison.Ordinal);
        using var fixture = new CatalogFixture();
        fixture.Bundled.Plugins["proxmox"] = new() { ["plugin.yaml"] = manifest + "\nnamespace: infra\n", ["plugin.js"] = CatalogFixture.Script };
        fixture.Folder.Plugins["proxmox"] = new() { ["plugin.yaml"] = manifest, ["plugin.js"] = CatalogFixture.Script };
        await fixture.StartAsync();

        Assert.Equal([(true, PluginState.Active), (false, PluginState.Invalid)], fixture.Catalog.Plugins.Select(entry => (entry.Bundle.IsBundled, entry.State)));
        Assert.True(fixture.Catalog.Find("proxmox")!.Bundle.IsBundled);
        Assert.Empty(fixture.Approvals.Stored);
    }

    [Fact]
    public async Task NewAndChangedVersions_AreAnnouncedOnceWhenQuiet()
    {
        using CatalogFixture fixture = await new CatalogFixture { Language = "de" }.WithSunshade().StartAsync();
        Assert.Empty(fixture.Notifications.Sent);

        // An editor or git writes file after file.
        fixture.Time.Advance(TimeSpan.FromSeconds(1));
        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"]["README.md"] = "1");
        fixture.Time.Advance(TimeSpan.FromSeconds(1));
        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"]["README.md"] = "2");
        fixture.Time.Advance(TimeSpan.FromSeconds(5));
        await fixture.Catalog.WhenIdleAsync();

        NotificationRequest sent = Assert.Single(fixture.Notifications.Sent);
        Assert.Equal((TestExecutionContext.OwnerA, "system:plugins", NotificationPriority.Normal, "plugin-sunshade", "system/config"), (sent.Owner, sent.Source, sent.Priority, sent.Tag, sent.Link));
        Assert.Equal("Das Plugin sunshade wartet auf Freigabe.", sent.Text);

        await fixture.ChangeAsync(() => { });
        fixture.Time.Advance(TimeSpan.FromMinutes(1));
        await fixture.Catalog.WhenIdleAsync();
        Assert.Single(fixture.Notifications.Sent);

        await fixture.DecideAsync();
        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"]["README.md"] = "3");
        fixture.Time.Advance(TimeSpan.FromSeconds(5));
        await fixture.Catalog.WhenIdleAsync();
        Assert.Equal(2, fixture.Notifications.Sent.Count);
    }

    [Fact]
    public async Task RestoredBeforeQuiet_IsNotAnnounced()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();
        fixture.Time.Advance(TimeSpan.FromSeconds(5));

        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"]["README.md"] = "1");
        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"].Remove("README.md"));
        fixture.Time.Advance(TimeSpan.FromSeconds(5));
        await fixture.Catalog.WhenIdleAsync();

        Assert.Empty(fixture.Notifications.Sent);
    }

    [Fact]
    public async Task Warnings_ForPendingAndInvalid()
    {
        using CatalogFixture fixture = new CatalogFixture().WithSunshade();
        fixture.Folder.Plugins["blinds"] = new() { ["plugin.yaml"] = "x: 1\n" };
        await fixture.StartAsync();
        var warnings = new PluginWarnings(fixture.Catalog, () => new ToolRegistry([]));

        IReadOnlyList<HealthCondition> conditions = await warnings.GetConditionsAsync(Ct);

        Assert.Equal([("plugin:sunshade", "plugin.pending"), ("plugin:blinds", "plugin.invalid")], conditions.Select(condition => (condition.Component, condition.Code)));
        Assert.All(conditions, condition => Assert.Equal(HealthSeverity.Warning, condition.Severity));

        fixture.Folder.Plugins.Remove("blinds");
        fixture.Folder.Changed();
        await fixture.Catalog.WhenIdleAsync();
        await fixture.DecideAsync();
        Assert.Empty(await warnings.GetConditionsAsync(Ct));
    }

    [Fact]
    public async Task Warning_WhenTheToolsClashWithAnotherSource()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();
        var registry = new ToolRegistry([], [new Provider(new FakeToolSource("mcp", isBuiltIn: false, new FakeTool("sunshade.other"))), new PluginToolSources(fixture.Catalog, fixture.Host, null!, null!)]);
        await registry.RefreshAsync(Ct);

        HealthCondition condition = Assert.Single(await new PluginWarnings(fixture.Catalog, () => registry).GetConditionsAsync(Ct));

        Assert.Equal(("plugin:sunshade", "plugin.tools_rejected"), (condition.Component, condition.Code));
    }

    [Fact]
    public async Task UnexpectedFailureOfACheck_RejectsOnlyThatPlugin()
    {
        using CatalogFixture fixture = new CatalogFixture { Scripts = new FailingScripts() }.WithSunshade();
        fixture.Folder.Plugins["advice"] = new() { ["plugin.yaml"] = "apiVersion: 1\nid: advice\nname: A\nversion: 1.0.0\ndescription: d\n", ["skills/shade-advice/SKILL.md"] = Skill };

        await fixture.StartAsync();

        Assert.Equal((PluginState.Invalid, PluginState.Pending), (fixture.Sunshade.State, fixture.Catalog.Find("advice")!.State));
        Assert.Contains(fixture.Log.Entries, entry => entry.StartsWith("Error: ", StringComparison.Ordinal));
    }

    private sealed class Provider(IToolSource source) : IToolSourceProvider
    {
        public IReadOnlyList<IToolSource> Sources => [source];
    }

    private sealed class FailingScripts : IPluginScriptHost
    {
        public PluginScriptParse Parse(string source, IReadOnlyCollection<string> tools) => throw new InvalidOperationException("broken");

        public Task<Result<string>> RunAsync(PluginScript script, PluginScriptCall call, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact]
    public async Task DatabaseFailure_ChangedPluginIsInactiveAndLogged()
    {
        using CatalogFixture fixture = await new CatalogFixture().WithSunshade().StartAsync();
        await fixture.DecideAsync();
        fixture.Approvals.Failure = new InvalidOperationException("database is locked");

        await fixture.ChangeAsync(() => fixture.Folder.Plugins["sunshade"]["README.md"] = "1");

        // The files differ from the approved ones, so the plugin must not stay active only because the database failed.
        Assert.NotEqual(PluginState.Active, fixture.Sunshade.State);
        Assert.Contains(fixture.Log.Entries, entry => entry.StartsWith("Error: ", StringComparison.Ordinal));

        fixture.Approvals.Failure = null;
        await fixture.ChangeAsync(() => { });
        Assert.Equal(PluginState.Pending, fixture.Sunshade.State);
    }
}
