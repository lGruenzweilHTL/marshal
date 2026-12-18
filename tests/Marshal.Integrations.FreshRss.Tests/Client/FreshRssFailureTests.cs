using System.Net;
using System.Text;
using Marshal.Abstractions;
using Marshal.Abstractions.Rss;
using Microsoft.Extensions.Options;

namespace Marshal.Integrations.FreshRss.Tests.Client;

public sealed class FreshRssFailureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Renewal_ServerDownAfterRejection_ReturnsTheLoginFailureNotAuthFailed()
    {
        var server = new Script((request, logins) =>
            request.RequestUri!.AbsolutePath.EndsWith("/accounts/ClientLogin", StringComparison.Ordinal)
                ? logins == 1 ? Ok("Auth=alice/token1\n") : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.Unauthorized));

        Result<IReadOnlyList<RssCategory>> result = await Client(server).ListCategoriesAsync(Ct);

        Assert.Equal("rss.unreachable", result.Error.Code);
        Assert.Contains("HTTP 503", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_Timeout_SaysDidNotAnswer()
    {
        var server = new Script((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/accounts/ClientLogin", StringComparison.Ordinal)
            ? Ok("Auth=alice/token1\n")
            : throw new TaskCanceledException("timed out", new TimeoutException()));

        Result<IReadOnlyList<RssCategory>> result = await Client(server).ListCategoriesAsync(Ct);

        Assert.Equal("rss.unreachable", result.Error.Code);
        Assert.Contains("did not answer in time", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Login_Timeout_SaysDidNotAnswer()
    {
        var server = new Script((_, _) => throw new TaskCanceledException("timed out", new TimeoutException()));

        Result<IReadOnlyList<RssCategory>> result = await Client(server).ListCategoriesAsync(Ct);

        Assert.Equal("rss.unreachable", result.Error.Code);
        Assert.Contains("did not answer in time", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_ConnectionRefused_NamesTheCause()
    {
        var server = new Script((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/accounts/ClientLogin", StringComparison.Ordinal)
            ? Ok("Auth=alice/token1\n")
            : throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"));

        Result<IReadOnlyList<RssCategory>> result = await Client(server).ListCategoriesAsync(Ct);

        Assert.Equal("rss.unreachable", result.Error.Code);
        Assert.Contains("ConnectionError", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_AnswersHtml_SaysNotJsonWithoutClaimingUnreachable()
    {
        var server = new Script((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/accounts/ClientLogin", StringComparison.Ordinal)
            ? Ok("Auth=alice/token1\n")
            : Ok("<html>maintenance</html>"));

        Result<IReadOnlyList<RssCategory>> result = await Client(server).ListCategoriesAsync(Ct);

        Assert.True(result.IsFailure);
        Assert.Contains("not JSON", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be reached", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_CallerCancels_StillThrows()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var server = new Script((_, _) => throw new TaskCanceledException("cancelled", null, cancelled.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(server).ListCategoriesAsync(cancelled.Token));
    }

    private static FreshRssClient Client(HttpMessageHandler handler) =>
        new(new PlainHttpClientFactory(handler), Options.Create(new FreshRssOptions { Url = new Uri("http://freshrss.test/"), UserName = "alice", ApiPassword = "api" }));

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) };

    private sealed class Script(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int _logins;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/accounts/ClientLogin", StringComparison.Ordinal))
                _logins++;
            return Task.FromResult(respond(request, _logins));
        }
    }
}
