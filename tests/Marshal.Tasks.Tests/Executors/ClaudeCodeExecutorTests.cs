using System.Net;
using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Executors;
using Marshal.Tasks.Executors;
using Marshal.Testing;
using Microsoft.Extensions.Options;

namespace Marshal.Tasks.Tests.Executors;

public sealed class ClaudeCodeExecutorTests
{
    private static readonly Uri _callback = new("http://marshal.test/api/v1/executor/callbacks/abc");

    private readonly RecordingHandler _handler = new();
    private readonly FakeSecretStore _secrets = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ClaudeCodeExecutorTests() => _secrets.Values["executor_host_token"] = "host-token";

    [Theory]
    [InlineData("""{"repository":"demo","prompt":"Add a feature file."}""", true)]
    [InlineData("""{"repository":"demo","prompt":"Fix it.","baseBranch":"develop"}""", true)]
    [InlineData("""{"repository":"other","prompt":"Add a feature file."}""", false)]
    [InlineData("""{"repository":"demo","prompt":" "}""", false)]
    [InlineData("""{"repository":"demo","prompt":"x","shell":"rm -rf /"}""", false)]
    [InlineData("""["demo"]""", false)]
    public void ValidateSpec_OnlyConfiguredRepositoriesAndKnownFields(string spec, bool valid)
    {
        Result result = Executor().ValidateSpec(JsonDocument.Parse(spec).RootElement);

        Assert.Equal(valid, result.IsSuccess);
        if (!valid)
            Assert.Equal("executor.invalid_spec", result.Error.Code);
    }

    [Fact]
    public void Description_ListsTheRepositories()
    {
        Assert.Contains("demo (the demo app)", Executor().Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_PostsTheSessionWithHostTokenAndCallback()
    {
        _handler.Respond(HttpStatusCode.Accepted, """{"id":"s-1","branch":"marshal/s-1"}""");
        JsonElement spec = JsonDocument.Parse("""{"repository":"demo","prompt":"Add a feature file.","baseBranch":"develop"}""").RootElement;

        Result<ExecutorStarted> started = await Executor().StartAsync(new ExecutorStart(Guid.NewGuid(), spec, _callback, "callback-token"), Ct);

        Assert.Equal(new ExecutorStarted("s-1", "demo"), started.Value);
        (HttpMethod method, Uri url, string? authorization, string? body) = Assert.Single(_handler.Requests);
        Assert.Equal((HttpMethod.Post, new Uri("http://executor.test:8080/sessions"), "Bearer host-token"), (method, url, authorization));
        JsonElement sent = JsonDocument.Parse(body!).RootElement;
        Assert.Equal(("demo", "Add a feature file.", "develop", _callback.ToString(), "callback-token"),
            (sent.GetProperty("repository").GetString(), sent.GetProperty("prompt").GetString(), sent.GetProperty("baseBranch").GetString(),
             sent.GetProperty("callbackUrl").GetString(), sent.GetProperty("callbackToken").GetString()));
    }

    [Fact]
    public async Task Start_HostRefusesOrIsDown_StartFailed()
    {
        _handler.Respond(HttpStatusCode.BadRequest, """{"error":"Unknown repository."}""");
        JsonElement spec = JsonDocument.Parse("""{"repository":"demo","prompt":"x"}""").RootElement;

        Result<ExecutorStarted> refused = await Executor().StartAsync(new ExecutorStart(Guid.NewGuid(), spec, _callback, "t"), Ct);
        _handler.Throw = true;
        Result<ExecutorStarted> down = await Executor().StartAsync(new ExecutorStart(Guid.NewGuid(), spec, _callback, "t"), Ct);

        Assert.Equal(("executor.start_failed", "executor.unavailable"), (refused.Error.Code, down.Error.Code));
        Assert.Equal(ErrorType.Unavailable, down.Error.Type);
    }

    [Fact]
    public async Task Start_HostTokenSecretMissing_Unavailable()
    {
        _secrets.Values.Clear();
        JsonElement spec = JsonDocument.Parse("""{"repository":"demo","prompt":"x"}""").RootElement;

        Result<ExecutorStarted> started = await Executor().StartAsync(new ExecutorStart(Guid.NewGuid(), spec, _callback, "t"), Ct);

        Assert.Equal(ErrorType.Unavailable, started.Error.Type);
        Assert.Empty(_handler.Requests);
    }

    [Fact]
    public async Task Start_HostRefuses_BodyCappedAndControlCharactersStripped()
    {
        _handler.Respond(HttpStatusCode.BadRequest, "oops\u001b[31m\r\n" + new string('x', 500));

        Result<ExecutorStarted> refused = await Executor().StartAsync(Start(), Ct);

        Assert.Equal("executor.start_failed", refused.Error.Code);
        Assert.DoesNotContain(refused.Error.Message, char.IsControl);
        Assert.True(refused.Error.Message.Length < 330, refused.Error.Message);
        Assert.Contains("oops", refused.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_HostAnswersWithoutJson_StartFailedNotJson()
    {
        _handler.Respond(HttpStatusCode.OK, "<html>bad gateway</html>");

        Result<ExecutorStarted> started = await Executor().StartAsync(Start(), Ct);

        Assert.Equal("executor.start_failed", started.Error.Code);
        Assert.Contains("not JSON", started.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Start_HostRejectsTheToken_SaysSo(HttpStatusCode status)
    {
        _handler.Respond(status, "");

        Result<ExecutorStarted> started = await Executor().StartAsync(Start(), Ct);

        Assert.Equal("executor.start_failed", started.Error.Code);
        Assert.Contains("token rejected", started.Error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Start_HostTimesOut_Unavailable()
    {
        _handler.Failure = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");

        Result<ExecutorStarted> started = await Executor().StartAsync(Start(), Ct);

        Assert.Equal(("executor.unavailable", ErrorType.Unavailable), (started.Error.Code, started.Error.Type));
        Assert.Contains("in time", started.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancel_HostDown_UnavailableNotStartFailed()
    {
        _handler.Throw = true;

        Result cancelled = await Executor().CancelAsync("s-1", Ct);

        Assert.Equal("executor.unavailable", cancelled.Error.Code);
    }

    [Fact]
    public async Task Cancel_DeletesTheSession()
    {
        _handler.Respond(HttpStatusCode.Accepted, "");

        Result cancelled = await Executor().CancelAsync("s-1", Ct);

        Assert.True(cancelled.IsSuccess);
        Assert.Equal((HttpMethod.Delete, new Uri("http://executor.test:8080/sessions/s-1")), (_handler.Requests[0].Method, _handler.Requests[0].Url));
    }

    [Fact]
    public async Task Merge_PostsTheRepositoryToTheSessionsMerge()
    {
        _handler.Respond(HttpStatusCode.OK, """{"merged":true}""");

        Result merged = await Executor().MergeAsync("s-1", "demo", Ct);

        Assert.True(merged.IsSuccess);
        (HttpMethod method, Uri url, string? authorization, string? body) = Assert.Single(_handler.Requests);
        Assert.Equal((HttpMethod.Post, new Uri("http://executor.test:8080/sessions/s-1/merge"), "Bearer host-token"), (method, url, authorization));
        Assert.Equal("demo", JsonDocument.Parse(body!).RootElement.GetProperty("repository").GetString());
    }

    [Theory]
    [InlineData(HttpStatusCode.Conflict, "executor.merge_conflict", ErrorType.Conflict)]
    [InlineData(HttpStatusCode.NotFound, "executor.merge_failed", ErrorType.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError, "executor.merge_failed", ErrorType.Failure)]
    public async Task Merge_HostRefuses_Failure(HttpStatusCode status, string code, ErrorType type)
    {
        _handler.Respond(status, """{"error":"conflict"}""");

        Result merged = await Executor().MergeAsync("s-1", "demo", Ct);

        Assert.Equal((code, type), (merged.Error.Code, merged.Error.Type));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Discard_PostsDiscard_GoneBranchIsFine(HttpStatusCode status)
    {
        _handler.Respond(status, "");

        Result discarded = await Executor().DiscardAsync("s-1", "demo", Ct);

        Assert.True(discarded.IsSuccess);
        Assert.Equal((HttpMethod.Post, new Uri("http://executor.test:8080/sessions/s-1/discard")), (_handler.Requests[0].Method, _handler.Requests[0].Url));
    }

    private static ExecutorStart Start() =>
        new(Guid.NewGuid(), JsonDocument.Parse("""{"repository":"demo","prompt":"x"}""").RootElement, _callback, "t");

    private ClaudeCodeExecutor Executor() => new(new SingleClientFactory(_handler), _secrets, Options.Create(new ExecutorOptions
    {
        ClaudeCode = new ClaudeCodeOptions
        {
            Url = new Uri("http://executor.test:8080/"),
            TokenSecret = "executor_host_token",
            Repositories = [new ExecutorRepository { Name = "demo", Description = "the demo app" }],
        },
    }));

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private HttpStatusCode _status = HttpStatusCode.OK;
        private string _body = "";

        public List<(HttpMethod Method, Uri Url, string? Authorization, string? Body)> Requests { get; } = [];

        public bool Throw { get; set; }

        public Exception? Failure { get; set; }

        public void Respond(HttpStatusCode status, string body) => (_status, _body) = (status, body);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Failure is not null)
                throw Failure;
            if (Throw)
                throw new HttpRequestException("Connection refused.");
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));
            return new HttpResponseMessage(_status) { Content = new StringContent(_body, System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
