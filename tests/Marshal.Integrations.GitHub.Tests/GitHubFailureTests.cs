using System.Net;
using System.Text;
using Marshal.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Integrations.GitHub.Tests;

public sealed class GitHubFailureTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ListJobs_UnexpectedPayload_ReturnsUnavailable()
    {
        Result<IReadOnlyList<GitHubJob>> result = await Client(Json("""{"message":"surprise"}""")).ListJobsAsync(GitHubRestClientTests.Marshal, 7001, Ct);

        Assert.Equal("repos.unavailable", result.Error.Code);
        Assert.Contains("unexpected", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListRuns_ArrayWhereObjectExpected_ReturnsUnavailable()
    {
        Result<IReadOnlyList<GitHubRun>> result = await Client(Json("[]")).ListRunsAsync(GitHubRestClientTests.Marshal, null, 20, Ct);

        Assert.Equal("repos.unavailable", result.Error.Code);
    }

    [Fact]
    public async Task ListPulls_ObjectWhereArrayExpected_ReturnsUnavailable()
    {
        Result<IReadOnlyList<GitHubPullSummary>> result = await Client(Json("{}")).ListPullsAsync(GitHubRestClientTests.Marshal, "open", 30, Ct);

        Assert.Equal("repos.unavailable", result.Error.Code);
    }

    [Fact]
    public async Task GetPull_MissingHead_ReturnsUnavailable()
    {
        Result<GitHubPull> result = await Client(Json("""{"number":1}""")).GetPullAsync(GitHubRestClientTests.Marshal, 1, Ct);

        Assert.Equal("repos.unavailable", result.Error.Code);
    }

    [Fact]
    public async Task Request_Timeout_SaysDidNotAnswer()
    {
        Result<IReadOnlyList<GitHubPullSummary>> result = await Client(_ => throw new TaskCanceledException("timed out", new TimeoutException()))
            .ListPullsAsync(GitHubRestClientTests.Marshal, "open", 30, Ct);

        Assert.Equal("repos.unavailable", result.Error.Code);
        Assert.Contains("did not answer in time", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_ConnectionRefused_SaysCannotBeReachedWithCause()
    {
        Result<IReadOnlyList<GitHubPullSummary>> result = await Client(_ => throw new HttpRequestException(HttpRequestError.ConnectionError, "refused"))
            .ListPullsAsync(GitHubRestClientTests.Marshal, "open", 30, Ct);

        Assert.Contains("cannot be reached", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionError", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_AnswersHtml_SaysNotJson()
    {
        Result<IReadOnlyList<GitHubPullSummary>> result = await Client(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>", Encoding.UTF8, "text/html") })
            .ListPullsAsync(GitHubRestClientTests.Marshal, "open", 30, Ct);

        Assert.Contains("not JSON", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("cannot be reached", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Download_Timeout_SaysDidNotAnswer()
    {
        Result result = await Client(_ => throw new TaskCanceledException("timed out", new TimeoutException()))
            .DownloadAsync(GitHubRestClientTests.Marshal, GitHubDownload.PullDiff, 42, (_, _) => Task.CompletedTask, Ct);

        Assert.Contains("did not answer in time", result.Error.Message, StringComparison.Ordinal);
    }

    private static Func<HttpRequestMessage, HttpResponseMessage> Json(string body) =>
        _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static GitHubRestClient Client(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new(new Factory(respond), GitHubRestClientTests.Options(), GitHubRestClientTests.Secrets(), new FakeTimeProvider());

    private sealed class Factory(Func<HttpRequestMessage, HttpResponseMessage> respond) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(respond));
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
    }
}
