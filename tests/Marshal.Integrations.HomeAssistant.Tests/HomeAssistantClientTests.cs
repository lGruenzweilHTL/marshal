using System.Net;
using Marshal.Abstractions;
using Microsoft.Extensions.Options;

namespace Marshal.Integrations.HomeAssistant.Tests;

public sealed class HomeAssistantClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Get_401Or403_SaysTokenRejected(HttpStatusCode status)
    {
        Result<System.Text.Json.JsonElement> result = await Client(status, "").GetAsync("api/config", Ct);

        Assert.True(result.IsFailure);
        Assert.Contains("rejected the access token", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CallService_EmptyOk_IsSuccess()
    {
        Result<System.Text.Json.JsonElement> result = await Client(HttpStatusCode.OK, "").CallServiceAsync("light", "turn_on", [], Ct);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Get_OtherStatus_KeepsHttpError()
    {
        Result<System.Text.Json.JsonElement> result = await Client(HttpStatusCode.NotFound, "").GetAsync("api/x", Ct);

        Assert.Equal("ha.http_error", result.Error.Code);
        Assert.Contains("404", result.Error.Message, StringComparison.Ordinal);
    }

    private static HomeAssistantClient Client(HttpStatusCode status, string body) =>
        new(new Factory(status, body), Options.Create(new HomeAssistantOptions { Url = new Uri("http://ha.lan:8123/"), Token = "t" }));

    private sealed class Factory(HttpStatusCode status, string body) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(status, body));
    }

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
