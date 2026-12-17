using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Api.Tests.Auth;
using Marshal.Api.Tests.Http;
using Marshal.Plugins.Catalog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Marshal.Api.Tests.Integrations;

/// <summary>The whole life of a plugin in the real host: added, approved, called by the model, changed and gone.</summary>
public sealed class PluginTurnTests : IAsyncLifetime
{
    private const string Plugins = "/api/v1/config/plugins";

    private const string Manifest = """
        apiVersion: 1
        id: sunshade
        name: Sunshade
        version: 1.0.0
        description: Sunshades and awnings
        connections:
          api: { auth: { type: header, name: Authorization, format: "Bearer {secret}" } }
        tools:
          status:
            description: Position of every sunshade.
            tier: safe
            parameters: { type: object, properties: { room: { type: string } }, required: [room] }
        """;

    private const string Script = """
        export function status({ room }, marshal) {
          return { room, position: marshal.http.get('api', 'position', { query: { room } }).json().position };
        }
        """;

    private readonly List<(string Path, string? Authorization)> _requests = [];
    private WebApplication _shades = null!;
    private MarshalApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Folder => Path.Combine(_factory.ConfigDirectory, "plugins", "sunshade");

    public async ValueTask InitializeAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        _shades = builder.Build();
        _shades.Urls.Add("http://127.0.0.1:0");
        _shades.MapGet("/position", (HttpRequest request) =>
        {
            _requests.Add((request.Path + request.QueryString, request.Headers.Authorization));
            return Results.Json(new { position = 73 });
        });
        await _shades.StartAsync(Ct);

        _factory = new MarshalApiFactory(AuthFactory.Local().ToSettings(0));
        await File.WriteAllTextAsync(Path.Combine(_factory.SecretsDirectory, "sunshade_token"), "very-secret-value", Ct);
        await File.WriteAllTextAsync(Path.Combine(_factory.ConfigDirectory, "plugins.yaml"), $"plugins:\n  sunshade:\n    connections:\n      api: {{ url: \"{_shades.Urls.Single()}/\", authSecret: sunshade_token }}\n", Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _shades.DisposeAsync();
    }

    [Fact]
    public async Task Plugin_AddedApprovedCalledAndChanged()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");

        // Added while Marshal runs: waiting, and the model does not see it.
        Directory.CreateDirectory(Folder);
        await File.WriteAllTextAsync(Path.Combine(Folder, "plugin.js"), Script, Ct);
        await File.WriteAllTextAsync(Path.Combine(Folder, "plugin.yaml"), Manifest, Ct);
        await WaitForStateAsync(PluginState.Pending);
        _factory.Model.ThenText("I cannot see the sunshades.");
        await TurnAsync(admin);
        Assert.DoesNotContain("sunshade_status", _factory.Model.Requests[^1].ToolNames);

        // Approved through the API.
        JsonElement detail = await admin.GetFromJsonAsync<JsonElement>($"{Plugins}/sunshade", Ct);
        HttpResponseMessage approved = await admin.PostAsJsonAsync($"{Plugins}/sunshade/decision", new { fingerprint = detail.GetProperty("fingerprint").GetString(), approve = true }, Ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        // Called by the model: the server gets the secret, the model gets the result as untrusted data.
        _factory.Model.ThenToolCall("sunshade_status", new { room = "kitchen" }).ThenText("The kitchen shade is at 73 %.");
        await TurnAsync(admin);
        Assert.Contains("sunshade_status", _factory.Model.Requests[^1].ToolNames);
        Assert.Equal(("/position?room=kitchen", "Bearer very-secret-value"), Assert.Single(_requests));
        string result = ToolResult(_factory.Model.Requests[^1].Messages);
        Assert.Contains("<untrusted-data source=\"plugin:sunshade\">", result, StringComparison.Ordinal);
        Assert.Contains("73", result, StringComparison.Ordinal);
        Assert.DoesNotContain("very-secret-value", string.Join('\n', _factory.Model.Requests.SelectMany(request => request.Messages).Select(message => message.Text)) + result, StringComparison.Ordinal);

        // Changed on disk: waiting again. The tool is gone, and a call by name reaches nothing.
        await File.AppendAllTextAsync(Path.Combine(Folder, "plugin.js"), "// one more line\n", Ct);
        await WaitForStateAsync(PluginState.Pending);
        _factory.Model.ThenToolCall("sunshade_status", new { room = "kitchen" }).ThenText("That is not available.");
        await TurnAsync(admin);
        Assert.DoesNotContain("sunshade_status", _factory.Model.Requests[^1].ToolNames);
        Assert.Single(_requests);
    }

    private static string ToolResult(IReadOnlyList<ChatMessage> messages) =>
        messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>().Last().Result?.ToString() ?? "";

    private static async Task TurnAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/conversation/turns", new { text = "how far down is the kitchen shade?" }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _ = await response.Content.ReadAsStringAsync(Ct);
    }

    private async Task WaitForStateAsync(PluginState state)
    {
        PluginCatalog catalog = _factory.Services.GetRequiredService<PluginCatalog>();
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (catalog.Find("sunshade")?.State != state)
        {
            Assert.True(DateTime.UtcNow < deadline, $"The plugin is {catalog.Find("sunshade")?.State.ToString() ?? "not there"}, expected {state}.");
            await Task.Delay(20, Ct);
        }
    }
}
