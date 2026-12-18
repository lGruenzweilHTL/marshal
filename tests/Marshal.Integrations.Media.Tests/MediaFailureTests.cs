using System.Net;
using System.Text;
using Marshal.Abstractions;
using Microsoft.Extensions.Options;

namespace Marshal.Integrations.Media.Tests;

public sealed class MediaFailureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Seerr_Timeout_SaysDidNotAnswer()
    {
        Result<IReadOnlyList<SeerrTitle>> result = await Seerr(_ => throw new TaskCanceledException("timed out", new TimeoutException())).SearchAsync("Dune", Ct);

        Assert.Equal("media.unavailable", result.Error.Code);
        Assert.Contains("did not answer in time", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arr_Timeout_SaysDidNotAnswer()
    {
        Result<IReadOnlyList<ArrQueueItem>> result = await Arr(_ => throw new TaskCanceledException("timed out", new TimeoutException())).GetQueueAsync(ArrKind.Sonarr, Ct);

        Assert.Equal("media.unavailable", result.Error.Code);
        Assert.Contains("did not answer in time", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seerr_ConnectionRefused_NamesTheCause()
    {
        Result<IReadOnlyList<SeerrTitle>> result = await Seerr(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")).SearchAsync("Dune", Ct);

        Assert.Contains("cannot be reached", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionError", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arr_ConnectionRefused_NamesTheCause()
    {
        Result<IReadOnlyList<ArrQueueItem>> result = await Arr(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused")).GetQueueAsync(ArrKind.Radarr, Ct);

        Assert.Contains("cannot be reached", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionError", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seerr_AnswersHtml_SaysNotJson()
    {
        Result<IReadOnlyList<SeerrTitle>> result = await Seerr(_ => Reply("<html>login</html>", "text/html")).SearchAsync("Dune", Ct);

        Assert.Contains("not JSON", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot be reached", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arr_AnswersHtml_SaysNotJson()
    {
        Result<IReadOnlyList<ArrQueueItem>> result = await Arr(_ => Reply("<html>login</html>", "text/html")).GetQueueAsync(ArrKind.Sonarr, Ct);

        Assert.Contains("not JSON", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot be reached", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seerr_SearchAnswersAnArray_ReturnsUnavailable()
    {
        Result<IReadOnlyList<SeerrTitle>> result = await Seerr(_ => Reply("[]")).SearchAsync("Dune", Ct);

        Assert.Equal("media.unavailable", result.Error.Code);
    }

    [Fact]
    public async Task Seerr_SearchAnswersNothing_ReturnsUnavailable()
    {
        Result<IReadOnlyList<SeerrTitle>> result = await Seerr(_ => Reply("")).SearchAsync("Dune", Ct);

        Assert.Equal("media.unavailable", result.Error.Code);
    }

    [Fact]
    public async Task Seerr_RequestsAnswerAnArray_ReturnsUnavailable()
    {
        Result<IReadOnlyList<SeerrRequest>> result = await Seerr(_ => Reply("[]")).GetRequestsAsync(10, Ct);

        Assert.Equal("media.unavailable", result.Error.Code);
    }

    [Fact]
    public async Task Seerr_TitleAnswersAnArray_ReturnsUnavailable()
    {
        Result<SeerrTitle> result = await Seerr(_ => Reply("[]")).GetTitleAsync(MediaType.Movie, 1, Ct);

        Assert.Equal("media.unavailable", result.Error.Code);
    }

    private static HttpResponseMessage Reply(string body, string mediaType = "application/json") =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    private static SeerrRestClient Seerr(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new Factory(respond), Options.Create(MediaTestSetup.Options()), MediaTestSetup.Secrets());

    private static ArrRestClient Arr(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new Factory(respond), Options.Create(MediaTestSetup.Options()), MediaTestSetup.Secrets());

    private sealed class Factory(Func<HttpRequestMessage, HttpResponseMessage> respond) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(respond));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
