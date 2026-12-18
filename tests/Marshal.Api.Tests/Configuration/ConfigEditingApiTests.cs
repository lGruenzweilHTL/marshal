using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Tests.Auth;
using Marshal.Api.Tests.Http;
using Marshal.Core.Configuration.Editing;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Configuration;

public sealed class ConfigEditingApiTests : IAsyncLifetime
{
    private const string Risk = "# keep me\nrisk:\n  - match: { tool: \"ha.*\", domain: lock }\n    tier: confirm\n";
    private const string Base = "/api/v1/config/files/";

    private MarshalApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory = new MarshalApiFactory(AuthFactory.Local().ToSettings(0));
        await SeedAsync(_factory);
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    private static async Task SeedAsync(MarshalApiFactory factory)
    {
        string config = factory.ConfigDirectory;
        await File.WriteAllTextAsync(Path.Combine(config, "risk.yaml"), Risk, Ct);
        await File.WriteAllTextAsync(Path.Combine(config, "satellites.yaml"), "satellites:\n  assist_satellite.kids_room:\n    verbosity: short\n", Ct);
        Directory.CreateDirectory(Path.Combine(config, "skills", "weather"));
        await File.WriteAllTextAsync(Path.Combine(config, "skills", "weather", "SKILL.md"), "---\nname: weather\ndescription: Answers weather questions.\n---\nUse the forecast.\n", Ct);
        Directory.CreateDirectory(Path.Combine(config, "tasks"));
        await File.WriteAllTextAsync(Path.Combine(config, "tasks", "briefing.yaml"), "name: briefing\n", Ct);
    }

    [Fact]
    public async Task NonAdmin_Gets403OnEveryEndpoint()
    {
        (HttpClient user, _) = await Browser.SignInAsync(_factory, "user");
        HttpClient machine = await _factory.ClientWithTokenAsync(ApiScopes.ConversationWrite);

        foreach (HttpClient client in new[] { user, machine })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/config/files", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Base + "risk.yaml", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(Base + "risk.yaml", new { text = "risk: []\n" }, Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync(Base + "risk.yaml", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/config/sources", Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/config/history/risk.yaml", Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task List_ShowsFilesWithVersionsAndWritability()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        JsonElement list = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config/files", Ct);

        Assert.True(list.GetProperty("editable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, list.GetProperty("blockedReason").ValueKind);
        JsonElement[] files = [.. list.GetProperty("files").EnumerateArray()];
        string[] paths = [.. files.Select(file => file.GetProperty("path").GetString()!)];
        Assert.Contains("risk.yaml", paths);
        Assert.Contains("satellites.yaml", paths);
        Assert.Contains("skills/weather/SKILL.md", paths);
        Assert.DoesNotContain("tasks/briefing.yaml", paths);
        JsonElement risk = files.Single(file => file.GetProperty("path").GetString() == "risk.yaml");
        Assert.Equal("risk", risk.GetProperty("kind").GetString());
        Assert.Equal(64, risk.GetProperty("version").GetString()!.Length);
        Assert.False(risk.GetProperty("requiresRestart").GetBoolean());
        Assert.Equal(JsonValueKind.Null, risk.GetProperty("reloadError").ValueKind);
    }

    [Fact]
    public async Task List_FailedReload_ShowsErrorOnFile()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        await File.WriteAllTextAsync(Path.Combine(_factory.ConfigDirectory, "skills", "weather", "SKILL.md"), "no frontmatter", Ct);
        _factory.Services.GetRequiredService<Marshal.Core.Skills.FileSkillCatalog>().Reload();

        JsonElement list = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config/files", Ct);

        JsonElement skill = list.GetProperty("files").EnumerateArray().Single(file => file.GetProperty("path").GetString() == "skills/weather/SKILL.md");
        Assert.Equal(JsonValueKind.String, skill.GetProperty("reloadError").ValueKind);
    }

    [Fact]
    public async Task Read_ReturnsTextVersionSchemaAndValues()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        HttpResponseMessage response = await admin.GetAsync(Base + "risk.yaml", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(Risk, body.GetProperty("text").GetString());
        Assert.Equal("risk", body.GetProperty("kind").GetString());
        string version = body.GetProperty("version").GetString()!;
        Assert.Equal($"\"{version}\"", response.Headers.ETag!.Tag);
        Assert.Equal(JsonValueKind.Object, body.GetProperty("schema").ValueKind);
        Assert.Equal("confirm", body.GetProperty("values").GetProperty("risk")[0].GetProperty("tier").GetString());
        Assert.Equal(JsonValueKind.Array, body.GetProperty("rawOnlyPaths").ValueKind);
    }

    [Fact]
    public async Task Read_Missing_Returns404NotFound_AndNotEditableReturns404()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        HttpResponseMessage missing = await admin.GetAsync(Base + "mcp/nothing.yaml", Ct);
        HttpResponseMessage notEditable = await admin.GetAsync(Base + "tasks/briefing.yaml", Ct);

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("config.not_found", await CodeAsync(missing));
        Assert.Equal(HttpStatusCode.NotFound, notEditable.StatusCode);
        Assert.Equal("config.not_editable", await CodeAsync(notEditable));
    }

    [Fact]
    public async Task Put_WithIfMatch_SavesAndReturnsNewVersion()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string version = await VersionAsync(admin, "risk.yaml");
        const string text = "risk:\n  - match: { tool: \"ha.*\" }\n    tier: forbidden\n";

        HttpResponseMessage response = await Send(admin, HttpMethod.Put, Base + "risk.yaml", new { text }, ifMatch: version);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        string newVersion = body.GetProperty("version").GetString()!;
        Assert.NotEqual(version, newVersion);
        Assert.Equal($"\"{newVersion}\"", response.Headers.ETag!.Tag);
        Assert.False(body.GetProperty("restartRequired").GetBoolean());
        Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(_factory.ConfigDirectory, "risk.yaml"), Ct));
    }

    [Fact]
    public async Task Put_StaleIfMatch_Returns409Conflict()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        HttpResponseMessage response = await Send(admin, HttpMethod.Put, Base + "risk.yaml", new { text = "risk: []\n" }, ifMatch: new string('0', 64));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("config.conflict", await CodeAsync(response));
        Assert.Equal(Risk, await File.ReadAllTextAsync(Path.Combine(_factory.ConfigDirectory, "risk.yaml"), Ct));
    }

    [Fact]
    public async Task Put_WithoutPrecondition_Returns428()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        HttpResponseMessage response = await admin.PutAsJsonAsync(Base + "risk.yaml", new { text = "risk: []\n" }, Ct);

        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
        Assert.Equal("config.precondition_required", await CodeAsync(response));
    }

    [Fact]
    public async Task ConfigSave_EmptyBody_Returns400()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        HttpResponseMessage response = await Send(admin, HttpMethod.Put, Base + "risk.yaml", new { }, ifMatch: "x");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("config.invalid_request", await CodeAsync(response));
    }

    [Fact]
    public async Task Put_IfNoneMatchStar_CreatesAndRefusesExisting()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        const string server = "id: tools\ntransport: http\nurl: http://127.0.0.1:1/mcp\n";

        HttpResponseMessage created = await Send(admin, HttpMethod.Put, Base + "mcp/tools.yaml", new { text = server }, ifNoneMatch: "*");
        HttpResponseMessage again = await Send(admin, HttpMethod.Put, Base + "mcp/tools.yaml", new { text = server }, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(server, await File.ReadAllTextAsync(Path.Combine(_factory.ConfigDirectory, "mcp", "tools.yaml"), Ct));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("config.conflict", await CodeAsync(again));
    }

    [Fact]
    public async Task Put_Invalid_Returns422WithErrorListWithoutValues()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string version = await VersionAsync(admin, "risk.yaml");

        HttpResponseMessage response = await Send(admin, HttpMethod.Put, Base + "risk.yaml", new { text = "risk:\n  - match: { tool: \"ha.*\" }\n    tier: maybe-secret-value\n" }, ifMatch: version);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        string raw = await response.Content.ReadAsStringAsync(Ct);
        using var document = JsonDocument.Parse(raw);
        Assert.Equal("config.invalid", document.RootElement.GetProperty("code").GetString());
        JsonElement error = document.RootElement.GetProperty("errors")[0];
        Assert.Contains("tier", error.GetProperty("path").GetString(), StringComparison.Ordinal);
        Assert.True(error.GetProperty("line").GetInt32() > 0);
        Assert.True(error.TryGetProperty("column", out _));
        Assert.False(string.IsNullOrEmpty(error.GetProperty("message").GetString()));
        Assert.DoesNotContain("maybe-secret-value", raw, StringComparison.Ordinal);
        Assert.Equal(Risk, await File.ReadAllTextAsync(Path.Combine(_factory.ConfigDirectory, "risk.yaml"), Ct));
    }

    [Fact]
    public async Task Put_TasksFile_Returns404NotEditable()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        HttpResponseMessage response = await Send(admin, HttpMethod.Put, Base + "tasks/briefing.yaml", new { text = "name: x\n" }, ifMatch: new string('0', 64));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("config.not_editable", await CodeAsync(response));
    }

    [Theory]
    [InlineData("..%2Fsecrets%2Fkey.yaml")]
    [InlineData("skills/.hidden/SKILL.md")]
    [InlineData(".risk.yaml.tmp")]
    public async Task UnsafePath_Returns400(string path)
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        HttpResponseMessage read = await admin.GetAsync(Base + path, Ct);
        HttpResponseMessage write = await Send(admin, HttpMethod.Put, Base + path, new { text = "a: 1\n" }, ifNoneMatch: "*");

        Assert.Equal(HttpStatusCode.BadRequest, read.StatusCode);
        Assert.Equal("config.invalid_path", await CodeAsync(read));
        Assert.Equal(HttpStatusCode.BadRequest, write.StatusCode);
    }

    [Fact]
    public async Task Patch_AppliesOperationsAndKeepsComments()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string version = await VersionAsync(admin, "satellites.yaml");

        HttpResponseMessage response = await Send(admin, HttpMethod.Patch, Base + "satellites.yaml", new
        {
            operations = new object[]
            {
                new { op = "set", path = @"satellites.assist_satellite\.kids_room.verbosity", value = "detailed" },
                new { op = "add", path = "satellites", key = "assist_satellite.kitchen", value = new { verbosity = "short" } },
            },
        }, ifMatch: version);

        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        string text = await File.ReadAllTextAsync(Path.Combine(_factory.ConfigDirectory, "satellites.yaml"), Ct);
        Assert.Contains("verbosity: detailed", text, StringComparison.Ordinal);
        Assert.Contains("assist_satellite.kitchen", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Patch_RawOnlyPath_Returns422RawOnly()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        await File.WriteAllTextAsync(Path.Combine(_factory.ConfigDirectory, "satellites.yaml"), "satellites:\n  a: &x\n    verbosity: short\n  b: *x\n", Ct);
        string version = await VersionAsync(admin, "satellites.yaml");

        HttpResponseMessage response = await Send(admin, HttpMethod.Patch, Base + "satellites.yaml", new
        {
            operations = new object[] { new { op = "set", path = "satellites.b.verbosity", value = "detailed" } },
        }, ifMatch: version);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("config.raw_only", await CodeAsync(response));
    }

    [Fact]
    public async Task Patch_UnknownOperation_Returns400()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string version = await VersionAsync(admin, "satellites.yaml");

        HttpResponseMessage response = await Send(admin, HttpMethod.Patch, Base + "satellites.yaml", new { operations = new object[] { new { op = "explode", path = "a" } } }, ifMatch: version);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Validate_RawText_ReportsErrorsWithoutWriting()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        JsonElement bad = await (await admin.PostAsJsonAsync("/api/v1/config/validate/risk.yaml", new { text = "risk:\n  - match: { tool: \"ha.*\" }\n    tier: maybe\n" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        JsonElement good = await (await admin.PostAsJsonAsync("/api/v1/config/validate/risk.yaml", new { text = "risk: []\n" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        JsonElement patch = await (await admin.PostAsJsonAsync("/api/v1/config/validate/satellites.yaml", new
        {
            operations = new object[] { new { op = "set", path = @"satellites.assist_satellite\.kids_room.verbosity", value = "nonsense" } },
        }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.False(bad.GetProperty("valid").GetBoolean());
        Assert.NotEmpty(bad.GetProperty("errors").EnumerateArray());
        Assert.True(good.GetProperty("valid").GetBoolean());
        Assert.False(patch.GetProperty("valid").GetBoolean());
        Assert.Equal(Risk, await File.ReadAllTextAsync(Path.Combine(_factory.ConfigDirectory, "risk.yaml"), Ct));
    }

    [Theory]
    [InlineData("risk.yaml")]
    [InlineData("satellites.yaml")]
    [InlineData("marshal.yaml")]
    [InlineData("mcp/new.yaml")]
    public async Task Validate_HalfTypedList_ReportsInvalidYaml(string path)
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        HttpResponseMessage response = await admin.PostAsJsonAsync("/api/v1/config/validate/" + path, new { text = "x: [1\nb: two\n" }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("valid").GetBoolean());
    }

    [Fact]
    public async Task Validate_NeitherTextNorOperations_Returns400()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/config/validate/risk.yaml", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Delete_RemovesFile_AndSkillPathRemovesFolder()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string skill = await VersionAsync(admin, "skills/weather/SKILL.md");

        HttpResponseMessage response = await Send(admin, HttpMethod.Delete, Base + "skills/weather/SKILL.md", null, ifMatch: skill);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(Directory.Exists(Path.Combine(_factory.ConfigDirectory, "skills", "weather")));
        Assert.Equal(HttpStatusCode.Conflict, (await Send(admin, HttpMethod.Delete, Base + "risk.yaml", null, ifMatch: new string('0', 64))).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await admin.DeleteAsync(Base + "risk.yaml", Ct)).StatusCode);
    }

    [Fact]
    public async Task History_ListReadAndRestore()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string version = await VersionAsync(admin, "risk.yaml");
        Assert.Equal(HttpStatusCode.OK, (await Send(admin, HttpMethod.Put, Base + "risk.yaml", new { text = "risk: []\n" }, ifMatch: version)).StatusCode);

        JsonElement list = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config/history/risk.yaml", Ct);
        JsonElement entry = Assert.Single(list.EnumerateArray());
        string id = entry.GetProperty("id").GetString()!;
        Assert.True(entry.TryGetProperty("createdAt", out _));
        Assert.False(entry.GetProperty("isFolder").GetBoolean());

        JsonElement snapshot = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/config/history-entries/{id}/risk.yaml", Ct);
        Assert.Equal(Risk, snapshot.GetProperty("files").GetProperty("risk.yaml").GetString());

        string current = await VersionAsync(admin, "risk.yaml");
        HttpResponseMessage restored = await Send(admin, HttpMethod.Post, $"/api/v1/config/restore/{id}/risk.yaml", null, ifMatch: current);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(Risk, await File.ReadAllTextAsync(Path.Combine(_factory.ConfigDirectory, "risk.yaml"), Ct));

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/config/history-entries/nope/risk.yaml", Ct)).StatusCode);
    }

    [Fact]
    public async Task Sources_ListsKeysAndRestartPending()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        JsonElement sources = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config/sources", Ct);

        Assert.Equal(JsonValueKind.Array, sources.GetProperty("sources").ValueKind);
        Assert.Equal(JsonValueKind.Array, sources.GetProperty("restartPending").ValueKind);
        Assert.All(sources.GetProperty("sources").EnumerateArray(), source =>
        {
            Assert.True(source.TryGetProperty("key", out _));
            Assert.Contains(source.GetProperty("origin").GetString(), new[] { "file", "variable", "default" });
        });
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task ReadOnlyDirectory_Returns409ReadOnly_AndSummaryNotEditable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses Unix file modes.");
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string version = await VersionAsync(admin, "risk.yaml");
        SetMode(_factory.ConfigDirectory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            HttpResponseMessage response = await Send(admin, HttpMethod.Put, Base + "risk.yaml", new { text = "risk: []\n" }, ifMatch: version);
            JsonElement list = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config/files", Ct);
            JsonElement summary = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config", Ct);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("config.read_only", await CodeAsync(response));
            Assert.False(list.GetProperty("editable").GetBoolean());
            Assert.Equal("readOnly", list.GetProperty("blockedReason").GetString());
            Assert.False(summary.GetProperty("editable").GetBoolean());
            Assert.Equal("readOnly", summary.GetProperty("editBlockedReason").GetString());
        }
        finally
        {
            SetMode(_factory.ConfigDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task Summary_Editable_WhenWritable()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        JsonElement summary = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config", Ct);

        Assert.True(summary.GetProperty("editable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("editBlockedReason").ValueKind);
    }

    [Fact]
    public async Task DemoMode_Returns409Demo_AndSummaryNotEditable()
    {
        // DemoConfigMode itself reads demo:enabled (own test); a full demo host needs the demo composition, so the flag is swapped here.
        await using var demo = new MarshalApiFactory(AuthFactory.Local().ToSettings(0))
        {
            TestServices = services => services.AddSingleton<IConfigDemoMode>(new DemoOn()),
        };
        await SeedAsync(demo);
        (HttpClient admin, _) = await Browser.SignInAsync(demo, "admin");
        string version = await VersionAsync(admin, "risk.yaml");

        HttpResponseMessage response = await Send(admin, HttpMethod.Put, Base + "risk.yaml", new { text = "risk: []\n" }, ifMatch: version);
        JsonElement summary = await admin.GetFromJsonAsync<JsonElement>("/api/v1/config", Ct);
        JsonElement validate = await (await admin.PostAsJsonAsync("/api/v1/config/validate/risk.yaml", new { text = "risk: []\n" }, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("config.demo", await CodeAsync(response));
        Assert.False(summary.GetProperty("editable").GetBoolean());
        Assert.Equal("demo", summary.GetProperty("editBlockedReason").GetString());
        Assert.True(validate.GetProperty("valid").GetBoolean());
    }

    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static void SetMode(string path, UnixFileMode mode) => File.SetUnixFileMode(path, mode);

    private sealed class DemoOn : IConfigDemoMode
    {
        public bool IsDemo => true;
    }

    private static async Task<string> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString()!;

    private static async Task<string> VersionAsync(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<JsonElement>(Base + path, Ct)).GetProperty("version").GetString()!;

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object? body, string? ifMatch = null, string? ifNoneMatch = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        if (ifMatch is not null)
            request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{ifMatch}\""));
        if (ifNoneMatch == "*")
            request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        return client.SendAsync(request, Ct);
    }
}
