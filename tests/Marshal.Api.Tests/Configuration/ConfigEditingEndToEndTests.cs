using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Marshal.Abstractions.Skills;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Tests.Auth;
using Marshal.Api.Tests.Http;
using Marshal.Testing;

namespace Marshal.Api.Tests.Configuration;

/// <summary>The config editor against a temp copy of <c>deploy/config.example</c>: edits reach the running host and touch only the edited lines.</summary>
public sealed class ConfigEditingEndToEndTests : IAsyncLifetime
{
    private const string Base = "/api/v1/config/files/";
    private const string Skill = "skills/house-status/SKILL.md";

    private readonly FakeTool _light = FakeTool.Safe("test.light").Returns("done");
    private MarshalApiFactory _factory = null!;
    private Dictionary<string, string> _original = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _factory = new MarshalApiFactory(AuthFactory.Local().ToSettings(0), _light);
        CopyDirectory(Path.Combine(RepositoryRoot(), "deploy", "config.example"), _factory.ConfigDirectory);
        _original = Snapshot();
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task FormPatchOfRisk_ChangesTheGuardDecisionOfTheNextTurn_AndOnlyAppendsLines()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        HttpClient api = await _factory.ClientWithTokenAsync(ApiScopes.ConversationWrite);
        _factory.Model.ThenToolCall("test_light", new { }).ThenText("Light is on.").ThenToolCall("test_light", new { }).ThenText("Needs your approval.");
        await TurnAsync(api, "c1", "turn the light on");
        Assert.Single(_light.Invocations); // no rule matches: the tool runs

        string version = await VersionAsync(admin, "risk.yaml");
        HttpResponseMessage patch = await Send(admin, HttpMethod.Patch, Base + "risk.yaml",
            new { operations = new object[] { new { op = "append", path = "risk", value = new { match = new { tool = "test.*" }, tier = "confirm" } } } }, version);
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        await TurnAsync(api, "c2", "turn the light on again");

        Assert.Single(_light.Invocations); // the new rule holds the second call for confirmation
        string[] before = _original["risk.yaml"].TrimEnd('\n').Split('\n');
        string[] after = File.ReadAllText(Path.Combine(_factory.ConfigDirectory, "risk.yaml")).TrimEnd('\n').Split('\n');
        Assert.Equal(before, after.Take(before.Length)); // existing lines, comments included, untouched
        Assert.Contains(after.Skip(before.Length), line => line.Contains("tier: confirm"));
    }

    [Fact]
    public async Task RawPutOfSkill_ReloadsTheCatalog_AndOnlyEditsTheDescription()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        var catalog = (ISkillCatalog)_factory.Services.GetService(typeof(ISkillCatalog))!;
        string[] lines = _original[Skill].Split('\n');
        int index = Array.FindIndex(lines, line => line.StartsWith("description:", StringComparison.Ordinal));
        string edited = "description: Reports the house state after an edit.";
        lines[index] = edited;
        string version = await VersionAsync(admin, Skill);

        HttpResponseMessage put = await Send(admin, HttpMethod.Put, Base + Skill, new { text = string.Join('\n', lines) }, version);

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal("Reports the house state after an edit.", catalog.Find("house-status")!.Description);
        AssertOnlyChanged(Skill, [(index, _original[Skill].Split('\n')[index], edited)]);
    }

    [Fact]
    public async Task OutsideEditBetweenReadAndSave_Returns409Conflict_AndKeepsTheOutsideEdit()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string version = await VersionAsync(admin, "risk.yaml");
        string outside = _original["risk.yaml"] + "# edited outside\n";
        await File.WriteAllTextAsync(Path.Combine(_factory.ConfigDirectory, "risk.yaml"), outside, Ct);

        HttpResponseMessage put = await Send(admin, HttpMethod.Put, Base + "risk.yaml", new { text = "risk: []\n" }, version);

        Assert.Equal(HttpStatusCode.Conflict, put.StatusCode);
        Assert.Equal("config.conflict", (await put.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Equal(outside, await File.ReadAllTextAsync(Path.Combine(_factory.ConfigDirectory, "risk.yaml"), Ct));
    }

    [Fact]
    public async Task UntouchedFiles_StayByteIdentical()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        string version = await VersionAsync(admin, "risk.yaml");
        await Send(admin, HttpMethod.Patch, Base + "risk.yaml",
            new { operations = new object[] { new { op = "set", path = "risk[0].tier", value = "safe" } } }, version);

        Dictionary<string, string> now = Snapshot();

        Assert.Equal(_original.Keys.Order(), now.Keys.Order());
        Assert.Equal(["risk.yaml"], now.Where(file => file.Value != _original[file.Key]).Select(file => file.Key));
    }

    private static async Task TurnAsync(HttpClient api, string conversation, string text)
    {
        var body = new { conversationId = conversation, text, language = "en", deviceId = "device-1", satelliteId = "assist_satellite.kitchen", areaId = "kitchen", inputMode = "text" };
        HttpResponseMessage response = await api.PostAsJsonAsync("/api/v1/conversation/turns", body, Ct);
        response.EnsureSuccessStatusCode();
        _ = await response.Content.ReadAsStringAsync(Ct);
    }

    /// <summary>The file differs from the original in exactly the given zero-based lines and nowhere else.</summary>
    private void AssertOnlyChanged(string path, (int Line, string Before, string After)[] changes)
    {
        string[] before = _original[path].Split('\n');
        string[] after = File.ReadAllText(Path.Combine(_factory.ConfigDirectory, path)).Split('\n');
        Assert.Equal(before.Length, after.Length);
        for (int i = 0; i < before.Length; i++)
        {
            (int Line, string Before, string After) change = changes.SingleOrDefault(c => c.Line == i);
            if (change.Before is null)
            {
                Assert.Equal(before[i], after[i]);
            }
            else
            {
                Assert.Equal(change.Before, before[i]);
                Assert.Equal(change.After, after[i]);
            }
        }
    }

    private Dictionary<string, string> Snapshot() =>
        Directory.EnumerateFiles(_factory.ConfigDirectory, "*", SearchOption.AllDirectories)
            .ToDictionary(file => Path.GetRelativePath(_factory.ConfigDirectory, file).Replace('\\', '/'), File.ReadAllText);

    private static string RepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "Marshal.sln")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)), overwrite: true);
    }

    private static async Task<string> VersionAsync(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<JsonElement>(Base + path, Ct)).GetProperty("version").GetString()!;

    private static Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object body, string ifMatch)
    {
        var request = new HttpRequestMessage(method, url) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{ifMatch}\""));
        return client.SendAsync(request, Ct);
    }
}
