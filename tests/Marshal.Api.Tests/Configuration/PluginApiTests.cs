using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Skills;
using Marshal.Abstractions.Tokens;
using Marshal.Abstractions.Tools;
using Marshal.Api.Tests.Auth;
using Marshal.Api.Tests.Http;
using Marshal.Plugins.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Configuration;

public sealed class PluginApiTests : IAsyncLifetime
{
    private const string Base = "/api/v1/config/plugins";

    private const string Manifest = """
        apiVersion: 1
        id: sunshade
        name: Sunshade
        version: 1.0.0
        description: Sunshades and awnings
        connections:
          api: { auth: { type: header, name: Authorization, format: "Bearer {secret}" } }
        settings:
          maxWind: { type: number, default: 40, description: Wind speed }
        tools:
          status:
            description: Position of <b>every</b> sunshade.
            parameters: { type: object, properties: {} }
        """;

    private const string Settings = "plugins:\n  sunshade:\n    connections: { api: { url: \"http://shades.lan/\", authSecret: sunshade_token } }\n    settings: { maxWind: 35 }\n";

    private MarshalApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Folder => Path.Combine(_factory.ConfigDirectory, "plugins", "sunshade");

    private PluginCatalog Catalog => _factory.Services.GetRequiredService<PluginCatalog>();

    public async ValueTask InitializeAsync()
    {
        _factory = new MarshalApiFactory(AuthFactory.Local().ToSettings(0));
        Directory.CreateDirectory(Path.Combine(Folder, "skills", "shade-advice"));
        await File.WriteAllTextAsync(Path.Combine(Folder, "plugin.yaml"), Manifest, Ct);
        await File.WriteAllTextAsync(Path.Combine(Folder, "plugin.js"), "export function status() { return 'v1'; }\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(Folder, "skills", "shade-advice", "SKILL.md"), "---\nname: shade-advice\ndescription: When to close.\n---\nAt noon.\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(_factory.ConfigDirectory, "plugins.yaml"), Settings, Ct);
        await File.WriteAllTextAsync(Path.Combine(_factory.SecretsDirectory, "sunshade_token"), "very-secret-value", Ct);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task List_ShowsStatePermissionsAndNoSecretValue()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        string body = await admin.GetStringAsync(Base, Ct);

        JsonElement plugin = Plugin(JsonDocument.Parse(body).RootElement);
        Assert.Equal(("pending", "pending", false), (plugin.GetProperty("state").GetString(), plugin.GetProperty("approval").GetString(), plugin.GetProperty("bundled").GetBoolean()));
        JsonElement permissions = plugin.GetProperty("permissions");
        JsonElement tool = Assert.Single(permissions.GetProperty("tools").EnumerateArray());
        Assert.Equal(("sunshade.status", "confirm", false, false), (tool.GetProperty("name").GetString(), tool.GetProperty("tier").GetString(), tool.GetProperty("trustedOutput").GetBoolean(), tool.GetProperty("persists").GetBoolean()));
        Assert.Equal(["GET"], tool.GetProperty("methods").EnumerateArray().Select(method => method.GetString()));
        JsonElement connection = Assert.Single(permissions.GetProperty("connections").EnumerateArray());
        Assert.Equal(("http://shades.lan/", false, "sunshade_token"), (connection.GetProperty("url").GetString(), connection.GetProperty("fixedUrl").GetBoolean(), connection.GetProperty("secret").GetString()));
        Assert.Equal("shade-advice", Assert.Single(permissions.GetProperty("skills").EnumerateArray()).GetProperty("name").GetString());
        Assert.DoesNotContain("very-secret-value", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task List_MissingSetting_NamesTheKey()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        await DecideAsync(admin, approve: true);
        await File.WriteAllTextAsync(Path.Combine(_factory.ConfigDirectory, "plugins.yaml"), "plugins: {}\n", Ct);
        _factory.Services.GetRequiredService<Marshal.Core.Configuration.YamlConfigFile<Marshal.Plugins.Settings.PluginsFile>>().Reload();
        await Catalog.WhenIdleAsync();

        JsonElement plugin = Plugin(await admin.GetFromJsonAsync<JsonElement>(Base, Ct));

        Assert.Equal(("incomplete", "approved"), (plugin.GetProperty("state").GetString(), plugin.GetProperty("approval").GetString()));
        Assert.Equal(["connections.api.url", "connections.api.authSecret"], plugin.GetProperty("missing").EnumerateArray().Select(key => key.GetString()));
    }

    [Fact]
    public async Task List_BrokenPlugin_ShowsItsProblems()
    {
        await File.WriteAllTextAsync(Path.Combine(Folder, "plugin.yaml"), Manifest + "\nports: [1]\n", Ct);
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        JsonElement plugin = Plugin(await admin.GetFromJsonAsync<JsonElement>(Base, Ct));

        Assert.Equal("invalid", plugin.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, plugin.GetProperty("approval").ValueKind);
        Assert.Equal("ports", Assert.Single(plugin.GetProperty("problems").EnumerateArray()).GetProperty("path").GetString());
    }

    [Fact]
    public async Task Read_ShowsFilesAndAfterAnUpdateTheApprovedOnes()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        JsonElement first = await admin.GetFromJsonAsync<JsonElement>($"{Base}/sunshade", Ct);
        Assert.Equal(["plugin.js", "plugin.yaml", "skills/shade-advice/SKILL.md"], first.GetProperty("files").EnumerateObject().Select(file => file.Name));
        Assert.Equal(JsonValueKind.Null, first.GetProperty("approvedFiles").ValueKind);

        await DecideAsync(admin, approve: true);
        await File.WriteAllTextAsync(Path.Combine(Folder, "plugin.yaml"), Manifest + "\n    tier: safe\n", Ct);
        await Wait(() => Catalog.Find("sunshade")!.State == PluginState.Pending);

        JsonElement update = await admin.GetFromJsonAsync<JsonElement>($"{Base}/sunshade", Ct);
        Assert.Equal(Manifest, update.GetProperty("approvedFiles").GetProperty("plugin.yaml").GetString());
        Assert.Equal("confirm", update.GetProperty("approvedPermissions").GetProperty("tools")[0].GetProperty("tier").GetString());
        Assert.Equal("safe", update.GetProperty("plugin").GetProperty("permissions").GetProperty("tools")[0].GetProperty("tier").GetString());
        Assert.NotEqual(first.GetProperty("fingerprint").GetString(), update.GetProperty("fingerprint").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"{Base}/nothing", Ct)).StatusCode);
    }

    [Fact]
    public async Task Approve_ToolsAndSkillsFromTheNextTurn_AndAudited_AndWithdrawn()
    {
        (HttpClient admin, OwnerId user) = await Browser.SignInAsync(_factory, "admin");
        Assert.DoesNotContain("sunshade.status", await ToolsAsync());

        HttpResponseMessage approved = await DecideAsync(admin, approve: true);

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal("active", (await approved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("state").GetString());
        Assert.Contains("sunshade.status", await ToolsAsync());
        Assert.NotNull(_factory.Services.GetRequiredService<ISkillCatalog>().Find("shade-advice"));
        JsonElement summary = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config", Ct);
        Assert.Equal("sunshade", Assert.Single(summary.GetProperty("skills").EnumerateArray()).GetProperty("plugin").GetString());
        string fingerprint = Catalog.Find("sunshade")!.Bundle.Fingerprint!;
        Assert.True(await _factory.WithDatabaseAsync(user, db => db.AuditEvents.AnyAsync(entry =>
            entry.Action == "plugin.approve" && entry.Target == "sunshade" && entry.ActorId == user.ToString() && entry.Details!.Contains(fingerprint), Ct)));

        await DecideAsync(admin, approve: false);

        Assert.DoesNotContain("sunshade.status", await ToolsAsync());
        Assert.Null(_factory.Services.GetRequiredService<ISkillCatalog>().Find("shade-advice"));
        Assert.True(await _factory.WithDatabaseAsync(user, db => db.AuditEvents.AnyAsync(entry => entry.Action == "plugin.reject", Ct)));
    }

    [Fact]
    public async Task Decide_FilesChangedDuringReview_Conflict()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string reviewed = Catalog.Find("sunshade")!.Bundle.Fingerprint!;
        await File.AppendAllTextAsync(Path.Combine(Folder, "plugin.js"), "// more\n", Ct);

        HttpResponseMessage response = await admin.PostAsJsonAsync($"{Base}/sunshade/decision", new { fingerprint = reviewed, approve = true }, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("plugin.changed", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.DoesNotContain("sunshade.status", await ToolsAsync());
    }

    [Fact]
    public async Task WithoutSignedInAdmin_Forbidden()
    {
        (HttpClient user, _) = await Browser.SignInAsync(_factory, "user");
        HttpClient token = await _factory.ClientWithTokenAsync(ApiScopes.Admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync(Base, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync($"{Base}/sunshade", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await token.GetAsync(Base, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await DecideAsync(user, approve: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await DecideAsync(token, approve: true)).StatusCode);
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task ReadOnlyConfig_CanStillApprove()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses Unix file modes.");
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        const UnixFileMode readOnly = UnixFileMode.UserRead | UnixFileMode.UserExecute;
        UnixFileMode before = File.GetUnixFileMode(_factory.ConfigDirectory);
        File.SetUnixFileMode(_factory.ConfigDirectory, readOnly);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await DecideAsync(admin, approve: true)).StatusCode);
            Assert.Contains("sunshade.status", await ToolsAsync());
        }
        finally
        {
            File.SetUnixFileMode(_factory.ConfigDirectory, before);
        }
    }

    [Fact]
    public async Task PluginsYaml_IsEditableAndCheckedAgainstTheManifest_PluginCodeIsNot()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        const string file = "/api/v1/config/files/plugins.yaml";
        JsonElement detail = await admin.GetFromJsonAsync<JsonElement>(file, Ct);
        string version = detail.GetProperty("version").GetString()!;
        Assert.Equal(35, detail.GetProperty("values").GetProperty("plugins").GetProperty("sunshade").GetProperty("settings").GetProperty("maxWind").GetInt32());
        Assert.Empty(detail.GetProperty("rawOnlyPaths").EnumerateArray());

        JsonElement wrong = await (await admin.PostAsJsonAsync("/api/v1/config/validate/plugins.yaml", new { text = "plugins:\n  sunshade:\n    settings:\n      maxWind: strong\n" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        JsonElement error = Assert.Single(wrong.GetProperty("errors").EnumerateArray());
        Assert.Equal(("plugins.sunshade.settings.maxWind", 4), (error.GetProperty("path").GetString(), error.GetProperty("line").GetInt32()));

        using var save = new HttpRequestMessage(HttpMethod.Put, file) { Content = JsonContent.Create(new { text = Settings.Replace("35", "20", StringComparison.Ordinal) }) };
        save.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        Assert.Equal(HttpStatusCode.OK, (await admin.SendAsync(save, Ct)).StatusCode);
        await Wait(() => Catalog.Find("sunshade")!.Configuration!.Settings["maxWind"].GetDouble() == 20);

        using var code = new HttpRequestMessage(HttpMethod.Put, "/api/v1/config/files/plugins/sunshade/plugin.js") { Content = JsonContent.Create(new { text = "evil" }) };
        code.Headers.TryAddWithoutValidation("If-None-Match", "*");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.SendAsync(code, Ct)).StatusCode);
        Assert.DoesNotContain("evil", await File.ReadAllTextAsync(Path.Combine(Folder, "plugin.js"), Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BrokenReloadOfPluginsYaml_ShownAndPreviousValuesStay()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        await File.WriteAllTextAsync(Path.Combine(_factory.ConfigDirectory, "plugins.yaml"), "plugins: [broken\n", Ct);
        _factory.Services.GetRequiredService<Marshal.Core.Configuration.YamlConfigFile<Marshal.Plugins.Settings.PluginsFile>>().Reload();

        JsonElement summary = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config", Ct);

        JsonElement error = Assert.Single(summary.GetProperty("errors").EnumerateArray(), entry => entry.GetProperty("file").GetString() == "plugins.yaml");
        Assert.True(error.GetProperty("previousVersionActive").GetBoolean());
        Assert.Equal("http://shades.lan/", Catalog.Find("sunshade")!.Configuration!.Connections["api"].Url.ToString());
        Assert.Contains("plugins.yaml", await admin.GetStringAsync("/api/v1/system/health", Ct), StringComparison.Ordinal);
    }

    private async Task<HttpResponseMessage> DecideAsync(HttpClient client, bool approve) =>
        await client.PostAsJsonAsync($"{Base}/sunshade/decision", new { fingerprint = Catalog.Find("sunshade")!.Bundle.Fingerprint, approve }, Ct);

    private async Task<string[]> ToolsAsync() =>
        [.. (await _factory.Services.GetRequiredService<IToolRegistry>().RefreshAsync(Ct)).Tools.Select(tool => tool.Id.ToString())];

    private static JsonElement Plugin(JsonElement list) =>
        Assert.Single(list.GetProperty("plugins").EnumerateArray(), plugin => plugin.GetProperty("id").GetString() == "sunshade");

    private static async Task Wait(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The change was not applied in time.");
            await Task.Delay(20, Ct);
        }
    }
}
