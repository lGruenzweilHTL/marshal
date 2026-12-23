using System.Net;
using System.Text;
using Marshal.Api.Models;
using Marshal.Core.Models;

namespace Marshal.Api.Tests.Models;

/// <summary>The probe against fake provider servers: every request is a listing request, never a completion.</summary>
public sealed class HttpModelCatalogProbeTests
{
    private static readonly Uri _ollama = new("http://ollama.test");
    private static readonly Uri _openAi = new("http://llama.test/v1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("qwen3:8b", ModelAvailability.Available)]
    [InlineData("bge-m3", ModelAvailability.Available)]
    [InlineData("qwen3:30b", ModelAvailability.Missing)]
    [InlineData("bge", ModelAvailability.Missing)]
    public async Task Ollama_ListsTheDownloadedModels(string model, ModelAvailability expected)
    {
        FakeProviderServer server = new FakeProviderServer().On("/api/tags", HttpStatusCode.OK, """{"models":[{"name":"qwen3:8b","model":"qwen3:8b"},{"name":"bge-m3:latest","model":"bge-m3:latest"}]}""");

        Assert.Equal(expected, await Probe(server, new ModelEndpoint(ModelProviders.Ollama, _ollama, null, model)));
        Assert.Equal(["GET /api/tags"], server.Requests);
    }

    [Fact]
    public async Task Ollama_NoAnswer_IsUnreachable()
    {
        FakeProviderServer server = new FakeProviderServer().Refuse();

        Assert.Equal(ModelAvailability.Unreachable, await Probe(server, new ModelEndpoint(ModelProviders.Ollama, _ollama, null, "qwen3:8b")));
    }

    [Fact]
    public async Task Ollama_ServerError_IsUnreachable()
    {
        FakeProviderServer server = new FakeProviderServer().On("/api/tags", HttpStatusCode.BadGateway, "bad gateway: secret-detail");

        Assert.Equal(ModelAvailability.Unreachable, await Probe(server, new ModelEndpoint(ModelProviders.Ollama, _ollama, null, "qwen3:8b")));
    }

    [Theory]
    [InlineData("qwen3", ModelAvailability.Available)]
    [InlineData("other", ModelAvailability.Missing)]
    public async Task OpenAiCompatible_ListsTheModels(string model, ModelAvailability expected)
    {
        FakeProviderServer server = new FakeProviderServer().On("/v1/models", HttpStatusCode.OK, """{"object":"list","data":[{"id":"qwen3","object":"model"}]}""");

        Assert.Equal(expected, await Probe(server, new ModelEndpoint(ModelProviders.OpenAiCompatible, _openAi, "key-1", model)));
        Assert.Equal(["GET /v1/models"], server.Requests);
        Assert.Equal("Bearer key-1", server.LastAuthorization);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task OpenAiCompatible_KeyRefused_IsUnauthorized(HttpStatusCode status)
    {
        FakeProviderServer server = new FakeProviderServer().On("/v1/models", status, """{"error":{"message":"Incorrect API key"}}""");

        Assert.Equal(ModelAvailability.Unauthorized, await Probe(server, new ModelEndpoint(ModelProviders.OpenAiCompatible, _openAi, "bad", "qwen3")));
    }

    [Fact]
    public async Task OpenAiCompatible_ServerWithoutListing_IsNotReportedAsMissing()
    {
        FakeProviderServer server = new FakeProviderServer().On("/v1/models", HttpStatusCode.NotFound, "");

        Assert.Equal(ModelAvailability.Available, await Probe(server, new ModelEndpoint(ModelProviders.OpenAiCompatible, _openAi, null, "qwen3")));
    }

    [Fact]
    public async Task Anthropic_KnownModel_IsAvailableAndSendsTheKeyAsHeader()
    {
        FakeProviderServer server = new FakeProviderServer().On("/v1/models/claude-sonnet-4-5", HttpStatusCode.OK, """{"id":"claude-sonnet-4-5-20250929","type":"model"}""");

        Assert.Equal(ModelAvailability.Available, await Probe(server, new ModelEndpoint(ModelProviders.Anthropic, null, "sk-test", "claude-sonnet-4-5")));
        Assert.Equal(["GET /v1/models/claude-sonnet-4-5"], server.Requests);
        Assert.Equal("sk-test", server.LastApiKey);
        Assert.Equal("api.anthropic.com", server.LastHost);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, ModelAvailability.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, ModelAvailability.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound, ModelAvailability.Missing)]
    [InlineData(HttpStatusCode.TooManyRequests, ModelAvailability.Available)]
    [InlineData(HttpStatusCode.InternalServerError, ModelAvailability.Unreachable)]
    public async Task Anthropic_StatusMapsToAvailability(HttpStatusCode status, ModelAvailability expected)
    {
        FakeProviderServer server = new FakeProviderServer().On("/v1/models/claude-sonnet-4-5", status, """{"type":"error"}""");

        Assert.Equal(expected, await Probe(server, new ModelEndpoint(ModelProviders.Anthropic, null, "sk-test", "claude-sonnet-4-5")));
    }

    private static Task<ModelAvailability> Probe(FakeProviderServer server, ModelEndpoint target) =>
        new HttpModelCatalogProbe(new HandlerClients(server)).ProbeAsync(target, Ct);

    private sealed class HandlerClients(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class FakeProviderServer : HttpMessageHandler
    {
        private readonly Dictionary<string, (HttpStatusCode Status, string Body)> _routes = [];
        private bool _refuse;

        public List<string> Requests { get; } = [];

        public string? LastAuthorization { get; private set; }

        public string? LastApiKey { get; private set; }

        public string? LastHost { get; private set; }

        public FakeProviderServer On(string path, HttpStatusCode status, string body)
        {
            _routes[path] = (status, body);
            return this;
        }

        public FakeProviderServer Refuse()
        {
            _refuse = true;
            return this;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            LastAuthorization = request.Headers.Authorization?.ToString();
            LastApiKey = request.Headers.TryGetValues("x-api-key", out IEnumerable<string>? values) ? values.Single() : null;
            LastHost = request.RequestUri.Host;
            if (_refuse)
                throw new HttpRequestException("Connection refused");

            (HttpStatusCode status, string body) = _routes.GetValueOrDefault(request.RequestUri.AbsolutePath, (HttpStatusCode.NotFound, ""));
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
