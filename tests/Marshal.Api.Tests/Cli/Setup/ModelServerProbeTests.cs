using Marshal.Api.Cli.Setup;
using Microsoft.AspNetCore.Builder;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class ModelServerProbeTests
{
    private static SetupDraft Draft(string provider, string endpoint = "http://models.test:11434", string? key = null) =>
        new()
        {
            Provider = provider,
            ModelEndpoint = endpoint,
            Secrets = key is null ? [] : new Dictionary<string, string> { [provider == "anthropic" ? "anthropic_key" : "openai_key"] = key },
        };

    private static ModelServerProbe Chat(HttpMessageHandler handler, string anthropic = "http://anthropic.test") =>
        new(new SetupHttp(handler), ModelRole.Chat, new Uri(anthropic));

    [Fact]
    public async Task Ollama_ListsTheModels()
    {
        await using FakeSetupServer server = await FakeSetupServer.StartAsync(app => app.MapGet("/api/tags", context =>
            FakeSetupServer.Json(context, new { models = new[] { new { name = "qwen3:8b" }, new { name = "bge-m3:latest" } } })));

        ProbeResult result = await Chat(server.Handler).ProbeAsync(Draft("ollama"), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, result.Status);
        Assert.Equal(["qwen3:8b", "bge-m3:latest"], result.Models);
        Assert.Equal(["GET /api/tags"], server.Requests);
    }

    [Fact]
    public async Task TheBundledOllama_IsNotTestableYet_AndNothingIsSent()
    {
        await using FakeSetupServer server = await FakeSetupServer.StartAsync(_ => { });

        ProbeResult result = await Chat(server.Handler).ProbeAsync(Draft("ollama", "http://ollama:11434"), CancellationToken.None);

        Assert.Equal(ProbeStatus.NotTestable, result.Status);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Ollama_Unreachable_IsAWarning()
    {
        ProbeResult result = await Chat(FakeSetupServer.Closed()).ProbeAsync(Draft("ollama"), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains("models.test", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAiCompatible_SendsTheKey_ListsTheModels_AndNamesARefusedKey()
    {
        string? authorization = null;
        await using FakeSetupServer server = await FakeSetupServer.StartAsync(app => app.MapGet("/v1/models", context =>
        {
            authorization = context.Request.Headers.Authorization;
            return authorization == "Bearer good" ? FakeSetupServer.Json(context, new { data = new[] { new { id = "qwen3" } } }) : FakeSetupServer.Json(context, new { error = "provider text" }, 401);
        }));

        ProbeResult ok = await Chat(server.Handler).ProbeAsync(Draft("openai-compatible", "http://models.test/v1", "good"), CancellationToken.None);
        ProbeResult refused = await Chat(server.Handler).ProbeAsync(Draft("openai-compatible", "http://models.test/v1", "bad"), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, ok.Status);
        Assert.Equal(["qwen3"], ok.Models);
        Assert.Equal(ProbeStatus.Warning, refused.Status);
        Assert.Contains("key", refused.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("provider text", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("bad", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAiCompatible_WithoutAListing_IsOkWithoutModels()
    {
        await using FakeSetupServer server = await FakeSetupServer.StartAsync(app => app.MapGet("/v1/models", context =>
        {
            context.Response.StatusCode = 404;
            return Task.CompletedTask;
        }));

        ProbeResult result = await Chat(server.Handler).ProbeAsync(Draft("openai-compatible", "http://models.test/v1"), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, result.Status);
        Assert.Empty(result.Models);
    }

    [Fact]
    public async Task Anthropic_SendsTheKeyAndVersionHeaders_AndListsTheModels()
    {
        string? version = null;
        await using FakeSetupServer server = await FakeSetupServer.StartAsync(app => app.MapGet("/v1/models", context =>
        {
            version = context.Request.Headers["anthropic-version"];
            return context.Request.Headers["x-api-key"] == "sk-good"
                ? FakeSetupServer.Json(context, new { data = new[] { new { id = "claude-haiku-5-5" }, new { id = "claude-sonnet-5-5" } } })
                : FakeSetupServer.Json(context, new { error = new { message = "invalid x-api-key" } }, 401);
        }));

        ProbeResult ok = await Chat(server.Handler).ProbeAsync(Draft("anthropic", "", "sk-good"), CancellationToken.None);
        ProbeResult refused = await Chat(server.Handler).ProbeAsync(Draft("anthropic", "", "sk-bad"), CancellationToken.None);

        Assert.Equal(["claude-haiku-5-5", "claude-sonnet-5-5"], ok.Models);
        Assert.Equal("2023-06-01", version);
        Assert.Equal(ProbeStatus.Warning, refused.Status);
        Assert.DoesNotContain("sk-bad", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("invalid x-api-key", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmbeddingRole_ProbesTheEmbeddingServer()
    {
        await using FakeSetupServer server = await FakeSetupServer.StartAsync(app => app.MapGet("/api/tags", context =>
            FakeSetupServer.Json(context, new { models = new[] { new { name = "bge-m3:latest" } } })));
        SetupDraft draft = Draft("anthropic", "");
        draft.EmbeddingProvider = "ollama";
        draft.EmbeddingEndpoint = "http://embed.test:11434";

        ProbeResult result = await new ModelServerProbe(new SetupHttp(server.Handler), ModelRole.Embedding, new Uri("http://anthropic.test")).ProbeAsync(draft, CancellationToken.None);

        Assert.Equal(["bge-m3:latest"], result.Models);
    }
}
