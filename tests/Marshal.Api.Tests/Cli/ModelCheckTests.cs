using Marshal.Abstractions;
using Marshal.Abstractions.Mcp;
using Marshal.Api.Cli.Checks;
using Marshal.Core.Mcp;
using Marshal.Core.Models;
using Marshal.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;

namespace Marshal.Api.Tests.Cli;

public sealed class ModelCheckTests
{
    private readonly Probe _probe = new();
    private readonly FakeChatClient _chat = new();
    private readonly FakeEmbeddingGenerator _embedding = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Models_AllAnswer_OneOkCheckPerModelAndOneForEmbedding()
    {
        _chat.ThenText("ok");

        IReadOnlyList<(string Id, InstanceCheckResult Result)> results = await RunAsync();

        Assert.Equal(["model:fast", "model:embedding"], results.Select(item => item.Id));
        Assert.All(results, item => Assert.Equal(InstanceCheckStatus.Ok, item.Result.Status));
        Assert.Equal(16, _chat.Requests[0].Options?.MaxOutputTokens);
        Assert.Equal(1, _embedding.CallCount);
    }

    [Fact]
    public async Task Models_OllamaModelMissing_NamesThePullCommandAndSendsNoCompletion()
    {
        _probe.Results["qwen3:4b"] = ModelAvailability.Missing;

        IReadOnlyList<(string Id, InstanceCheckResult Result)> results = await RunAsync();

        InstanceCheckResult result = results[0].Result;
        Assert.Equal(InstanceCheckStatus.Failed, result.Status);
        Assert.Contains("ollama pull qwen3:4b", result.Fix, StringComparison.Ordinal);
        Assert.Empty(_chat.Requests);
    }

    [Theory]
    [InlineData(ModelAvailability.Unreachable, "could not be reached")]
    [InlineData(ModelAvailability.Unauthorized, "refuses the API key")]
    public async Task Models_ProviderProblem_FailsWithAFixAndNeverCallsTheModel(ModelAvailability availability, string expected)
    {
        _probe.Results["qwen3:4b"] = availability;

        IReadOnlyList<(string Id, InstanceCheckResult Result)> results = await RunAsync();

        Assert.Equal(InstanceCheckStatus.Failed, results[0].Result.Status);
        Assert.Contains(expected, results[0].Result.Message, StringComparison.Ordinal);
        Assert.NotNull(results[0].Result.Fix);
        Assert.Empty(_chat.Requests);
    }

    [Fact]
    public async Task Models_NoEmbeddingConfigured_OnlyTheModelIsChecked()
    {
        _chat.ThenText("ok");

        IReadOnlyList<(string Id, InstanceCheckResult Result)> results = await RunAsync(withEmbedding: false);

        Assert.Equal(["model:fast"], results.Select(item => item.Id));
    }

    [Fact]
    public async Task McpServer_Http_ListsToolsAndReportsOk()
    {
        await using var server = new FakeMcpServer();
        var catalog = new FakeMcpServerCatalog();
        McpServerDefinition definition = new() { Id = "docs", Namespace = "docs", Transport = McpTransportKind.Http, Url = new Uri("http://docs.invalid/mcp"), File = "docs.yaml" };

        InstanceCheckResult result = await new McpServerCheck(definition, catalog, new Transports(server)).RunAsync(Ct);

        Assert.Equal(InstanceCheckStatus.Ok, result.Status);
    }

    [Fact]
    public async Task McpServer_Stdio_IsSkippedNotStarted()
    {
        InstanceCheckResult result = await new McpServerCheck(FakeMcpServerCatalog.Server("local"), new FakeMcpServerCatalog(), new Transports(null)).RunAsync(Ct);

        Assert.Equal(InstanceCheckStatus.Skipped, result.Status);
    }

    [Fact]
    public async Task McpServer_SecretCannotBeResolved_FailsNamingOnlyTheCode()
    {
        var catalog = new FakeMcpServerCatalog { ResolveError = new Error("mcp.secret_missing", "secret abc123 not found") };
        McpServerDefinition definition = new() { Id = "docs", Namespace = "docs", Transport = McpTransportKind.Http, Url = new Uri("http://docs.invalid/mcp"), File = "docs.yaml" };

        InstanceCheckResult result = await new McpServerCheck(definition, catalog, new Transports(null)).RunAsync(Ct);

        Assert.Equal(InstanceCheckStatus.Failed, result.Status);
        Assert.Contains("mcp.secret_missing", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", result.Message, StringComparison.Ordinal);
    }

    private async Task<IReadOnlyList<(string Id, InstanceCheckResult Result)>> RunAsync(bool withEmbedding = true)
    {
        var routing = new ModelRoutingOptions
        {
            Models = { ["fast"] = new ModelOptions { Provider = ModelProviders.Ollama, Model = "qwen3:4b" } },
            Embedding = withEmbedding ? new EmbeddingModelOptions { Provider = ModelProviders.Ollama, Model = "bge-m3" } : null,
        };
        var source = new ModelCheckSource(Options.Create(routing), new ChatFactory(_chat), new EmbeddingFactory(_embedding), _probe);
        var results = new List<(string, InstanceCheckResult)>();
        foreach (IInstanceCheck check in source.GetChecks())
            results.Add((check.Id, await check.RunAsync(Ct)));
        return results;
    }

    private sealed class Probe : IModelCatalogProbe
    {
        public Dictionary<string, ModelAvailability> Results { get; } = [];

        public Task<ModelAvailability> ProbeAsync(ModelEndpoint target, CancellationToken cancellationToken) =>
            Task.FromResult(Results.GetValueOrDefault(target.Model, ModelAvailability.Available));
    }

    private sealed class ChatFactory(IChatClient client) : IChatClientFactory
    {
        public IChatClient Create(string key, ModelOptions options) => client;
    }

    private sealed class EmbeddingFactory(IEmbeddingGenerator<string, Embedding<float>> generator) : IEmbeddingGeneratorFactory
    {
        public IEmbeddingGenerator<string, Embedding<float>> Create(EmbeddingModelOptions options) => generator;
    }

    private sealed class Transports(FakeMcpServer? server) : IMcpTransportFactory
    {
        public IClientTransport Create(McpConnectionSettings settings) => server!.CreateTransport();
    }
}
