using System.Net;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.Mcp;

namespace Marshal.Integrations.HomeAssistant.Tests;

public sealed class HaMcpEndpointResolverTests
{
    private const string Assist = "http://ha.lan:8123/api/mcp/assist";
    private const string Main = "http://ha.lan:8123/api/mcp";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Handler _handler = new(HttpStatusCode.MethodNotAllowed);

    [Fact]
    public async Task ExposedOnlyAddressPresent_KeepsItAndIsExposedOnly()
    {
        var resolver = new HaMcpEndpointResolver(new Factory(_handler));

        Uri? endpoint = await resolver.ResolveAsync(Settings(Assist), Ct);

        Assert.Equal(new Uri(Assist), endpoint);
        Assert.True(resolver.ExposedOnly);
        Assert.Empty(await resolver.GetConditionsAsync(Ct));
        Assert.Equal("/api/mcp/assist", Assert.Single(_handler.Requests).Path);
        Assert.Equal("Bearer t", _handler.Requests[0].Authorization);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ExposedOnlyAddressAnswers_AnyStatusButNotFound_KeepsIt(HttpStatusCode status)
    {
        var resolver = new HaMcpEndpointResolver(new Factory(new Handler(status)));

        Uri? endpoint = await resolver.ResolveAsync(Settings(Assist), Ct);

        Assert.Equal(new Uri(Assist), endpoint);
        Assert.True(resolver.ExposedOnly);
    }

    [Fact]
    public async Task ExposedOnlyAddressNotFound_FallsBackToMainAddressWithWarning()
    {
        var resolver = new HaMcpEndpointResolver(new Factory(new Handler(HttpStatusCode.NotFound)));

        Uri? endpoint = await resolver.ResolveAsync(Settings(Assist), Ct);

        Assert.Equal(new Uri(Main), endpoint);
        Assert.False(resolver.ExposedOnly);
        HealthCondition condition = Assert.Single(await resolver.GetConditionsAsync(Ct));
        Assert.Equal("ha.mcp_not_exposed_only", condition.Code);
        Assert.Equal(HealthSeverity.Warning, condition.Severity);
        Assert.Contains("Home Assistant", condition.Message.En, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WarningGoesAwayWhenHomeAssistantIsUpdated()
    {
        var handler = new Handler(HttpStatusCode.NotFound);
        var resolver = new HaMcpEndpointResolver(new Factory(handler));
        await resolver.ResolveAsync(Settings(Assist), Ct);

        handler.Status = HttpStatusCode.MethodNotAllowed;
        Uri? endpoint = await resolver.ResolveAsync(Settings(Assist), Ct);

        Assert.Equal(new Uri(Assist), endpoint);
        Assert.True(resolver.ExposedOnly);
        Assert.Empty(await resolver.GetConditionsAsync(Ct));
    }

    [Fact]
    public async Task ServerDown_KeepsConfiguredAddressAndIsNotExposedOnly()
    {
        var resolver = new HaMcpEndpointResolver(new Factory(new Handler(HttpStatusCode.OK) { Fail = true }));

        Uri? endpoint = await resolver.ResolveAsync(Settings(Assist), Ct);

        Assert.Equal(new Uri(Assist), endpoint);
        Assert.False(resolver.ExposedOnly);
        Assert.Empty(await resolver.GetConditionsAsync(Ct));
    }

    [Fact]
    public async Task ServerDownAfterFallback_KeepsTheWarning()
    {
        var handler = new Handler(HttpStatusCode.NotFound);
        var resolver = new HaMcpEndpointResolver(new Factory(handler));
        await resolver.ResolveAsync(Settings(Assist), Ct);

        handler.Fail = true;
        await resolver.ResolveAsync(Settings(Assist), Ct);

        Assert.Single(await resolver.GetConditionsAsync(Ct));
    }

    [Fact]
    public async Task MainAddressConfigured_IsKeptWithoutAProbeAndIsNotExposedOnly()
    {
        var resolver = new HaMcpEndpointResolver(new Factory(_handler));

        Uri? endpoint = await resolver.ResolveAsync(Settings(Main), Ct);

        Assert.Equal(new Uri(Main), endpoint);
        Assert.False(resolver.ExposedOnly);
        Assert.Empty(_handler.Requests);
        Assert.Empty(await resolver.GetConditionsAsync(Ct));
    }

    [Theory]
    [InlineData("http://paperless:8000/mcp")]
    [InlineData("http://ha.lan:8123/api/mcpx")]
    [InlineData("http://ha.lan:8123/other/api/mcp/assist/more")]
    public async Task OtherServers_AreNotHandled(string url)
    {
        var resolver = new HaMcpEndpointResolver(new Factory(_handler));

        Assert.Null(await resolver.ResolveAsync(Settings(url), Ct));
        Assert.Empty(_handler.Requests);
        Assert.False(resolver.ExposedOnly);
    }

    [Fact]
    public async Task BeforeAnyConnection_IsNotExposedOnly()
    {
        var resolver = new HaMcpEndpointResolver(new Factory(_handler));

        Assert.False(resolver.ExposedOnly);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task HomeAssistantBehindAPath_KeepsThePathPrefix()
    {
        var resolver = new HaMcpEndpointResolver(new Factory(new Handler(HttpStatusCode.NotFound)));

        Uri? endpoint = await resolver.ResolveAsync(Settings("https://example.org/ha/api/mcp/assist"), Ct);

        Assert.Equal(new Uri("https://example.org/ha/api/mcp"), endpoint);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ServerOtherThanHa_OnExposedOnlyAddress_DoesNotChangeTheState(bool otherFirst)
    {
        var resolver = new HaMcpEndpointResolver(new Factory(_handler));

        if (otherFirst)
            Assert.Null(await resolver.ResolveAsync(Settings("http://second.lan:8123/api/mcp/assist", "home2"), Ct));
        Assert.Equal(new Uri(Main), await resolver.ResolveAsync(Settings(Main), Ct));
        if (!otherFirst)
            Assert.Null(await resolver.ResolveAsync(Settings("http://second.lan:8123/api/mcp/assist", "home2"), Ct));

        Assert.False(resolver.ExposedOnly);
        Assert.Empty(_handler.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ServerOtherThanHa_OnMainAddress_DoesNotChangeTheState(bool otherFirst)
    {
        var resolver = new HaMcpEndpointResolver(new Factory(_handler));

        if (otherFirst)
            Assert.Null(await resolver.ResolveAsync(Settings(Main, "home2"), Ct));
        Assert.Equal(new Uri(Assist), await resolver.ResolveAsync(Settings(Assist), Ct));
        if (!otherFirst)
            Assert.Null(await resolver.ResolveAsync(Settings(Main, "home2"), Ct));

        Assert.True(resolver.ExposedOnly);
    }

    [Fact]
    public async Task ServerOtherThanHa_NotFound_DoesNotRaiseTheWarning()
    {
        var resolver = new HaMcpEndpointResolver(new Factory(new Handler(HttpStatusCode.NotFound)));

        Assert.Null(await resolver.ResolveAsync(Settings(Assist, "home2"), Ct));

        Assert.Empty(await resolver.GetConditionsAsync(Ct));
    }

    private static McpConnectionSettings Settings(string url, string id = "ha") => new(
        new McpServerDefinition { Id = id, Namespace = id, Transport = McpTransportKind.Http, Url = new Uri(url), File = "ha.yaml" },
        new Dictionary<string, string> { ["Authorization"] = "Bearer t" },
        new Dictionary<string, string>());

    private sealed class Factory(Handler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class Handler(HttpStatusCode status) : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = status;

        public bool Fail { get; set; }

        public List<(string Path, string? Authorization)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsolutePath, request.Headers.Authorization?.ToString()));
            if (Fail)
                throw new HttpRequestException("connection refused");

            return Task.FromResult(new HttpResponseMessage(Status));
        }
    }
}
