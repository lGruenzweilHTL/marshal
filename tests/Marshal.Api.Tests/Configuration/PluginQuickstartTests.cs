using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Abstractions.Setup;
using Marshal.Abstractions.Tools;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Tests.Auth;
using Marshal.Api.Tests.Http;
using Marshal.Core.Configuration.Editing;
using Marshal.Plugins.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Configuration;

/// <summary>The plugin the installer copies into <c>config/plugins/</c>: it must load as pending and work once approved.</summary>
public sealed class PluginQuickstartTests : IAsyncLifetime
{
    private const string Base = "/api/v1/config/plugins";

    private MarshalApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory = new MarshalApiFactory(AuthFactory.Local().ToSettings(0));
        var draft = new SetupDraft { FastModel = "m", StandardModel = "m", ModelEndpoint = "http://ollama:11434", EmbeddingEndpoint = "http://ollama:11434", EmbeddingModel = "e", Services = ["plugin"] };
        var renderer = new SetupRenderer(new YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example"), Path.Combine(AppContext.BaseDirectory, "templates", "plugins"));
        foreach (SetupFile file in renderer.Render(draft, "1.2.3", null).Value.Where(file => file.Path.StartsWith("config/plugins/", StringComparison.Ordinal)))
        {
            string path = Path.Combine(_factory.ConfigDirectory, file.Path["config/".Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, file.Content, Ct);
        }
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task CopiedPlugin_LoadsAsPending_AndWorksAfterApproval()
    {
        (HttpClient admin, _) = await Browser.SignInAsync(_factory, "admin");
        JsonElement listed = JsonDocument.Parse(await admin.GetStringAsync(Base, Ct)).RootElement;
        JsonElement plugin = Assert.Single(listed.GetProperty("plugins").EnumerateArray(), entry => entry.GetProperty("id").GetString() == "example");
        Assert.Equal("pending", plugin.GetProperty("state").GetString());
        Assert.DoesNotContain("example.current", await ToolsAsync());

        HttpResponseMessage approved = await admin.PostAsJsonAsync($"{Base}/example/decision", new { fingerprint = _factory.Services.GetRequiredService<PluginCatalog>().Find("example")!.Bundle.Fingerprint, approve = true }, Ct);

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal("active", (await approved.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("state").GetString());
        Assert.Contains("example.current", await ToolsAsync());
    }

    private async Task<string[]> ToolsAsync() =>
        [.. (await _factory.Services.GetRequiredService<IToolRegistry>().RefreshAsync(Ct)).Tools.Select(tool => tool.Id.ToString())];
}
