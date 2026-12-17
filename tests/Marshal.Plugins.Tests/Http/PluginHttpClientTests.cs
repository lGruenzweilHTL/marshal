using System.Diagnostics;
using System.Text;
using Marshal.Abstractions;
using Marshal.Plugins.Http;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Tests.Scripting;
using Microsoft.AspNetCore.Http;

namespace Marshal.Plugins.Tests.Http;

public sealed class PluginHttpClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("shades", "/v1/shades")]
    [InlineData("", "/v1/")]
    [InlineData("shades/west%20side", "/v1/shades/west%20side")]
    [InlineData("shades?open=1", "/v1/shades?open=1&q=a%20b%26c")]
    [InlineData("a..b/.hidden/...", "/v1/a..b/.hidden/...")]
    [InlineData("@other.example/", "/v1/@other.example/")]
    public async Task Request_StaysBelowTheBasePath(string path, string target)
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(new Uri(server.Url, "v1/"));

        Result<PluginHttpResponse> result = path.Contains('?', StringComparison.Ordinal) ? await http.GetAsync(path, ("q", "a b&c")) : await http.GetAsync(path);

        Assert.Equal((200, "application/json", "{\"ok\":true}"), (result.Value.Status, result.Value.ContentType, Encoding.UTF8.GetString(result.Value.Body)));
        PluginServer.Received received = Assert.Single(server.Requests);
        Assert.Equal(Uri.UnescapeDataString(target), Uri.UnescapeDataString(received.Target));
        Assert.Equal("Marshal", received.Headers["User-Agent"]);
        Assert.False(received.Headers.ContainsKey("Cookie"));
    }

    [Theory]
    [InlineData("https://other.example/")]
    [InlineData("//other.example/")]
    [InlineData("\\\\other.example\\x")]
    [InlineData("/\\other.example/")]
    [InlineData("file:///etc/passwd")]
    [InlineData("/admin")]
    [InlineData("/v1evil")]
    [InlineData("../admin")]
    [InlineData("x/../../admin")]
    [InlineData("x/../y")]
    [InlineData("./x")]
    [InlineData("%2e%2e/admin")]
    [InlineData(".%2E/admin")]
    [InlineData("..%2fadmin")]
    [InlineData("x/..%5c..%5cadmin")]
    [InlineData("%252e%252e%252fadmin")]
    [InlineData("%25252e%25252e/admin")]
    [InlineData("x#fragment")]
    [InlineData("x\r\nHost: other.example")]
    [InlineData("\t//other.example/")]
    public async Task RequestOutsideTheConnection_RefusedBeforeItIsSent(string path)
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(new Uri(server.Url, "v1/"));

        Result<PluginHttpResponse> result = await http.GetAsync(path);

        Assert.Equal("plugin.request_refused", result.Error.Code);
        Assert.DoesNotContain("other.example", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    [Theory]
    [InlineData("POST", "api")]
    [InlineData("TRACE", "api")]
    [InlineData("GET\r\nX: y", "api")]
    [InlineData("GET", "other")]
    public async Task UndeclaredMethodOrConnection_Refused(string method, string connection)
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url);

        Result<PluginHttpResponse> result = await http.SendAsync(new PluginHttpRequest(connection, method, "x", []));

        Assert.Equal(("plugin.request_refused", ErrorType.Failure), (result.Error.Code, result.Error.Type));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task UndeclaredWrite_CannotBeCaughtByTheScript()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url);

        Result<string> result = await new ScriptRunner { RealHttp = http.Open() }.RunAsync("try { marshal.http.request('api', { method: 'post', path: 'x' }); } catch (e) {} return 'sent';");

        Assert.Equal("plugin.request_refused", result.Error.Code);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Body_SentWithItsContentType()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Methods = ["POST"] };

        await http.SendAsync(new PluginHttpRequest("api", "POST", "x", [], "{\"ä\":1}", "application/json", "application/json, text/plain"));

        PluginServer.Received received = Assert.Single(server.Requests);
        Assert.Equal(("POST", "{\"ä\":1}", "application/json; charset=utf-8", "application/json, text/plain"), (received.Method, received.Body, received.Headers["Content-Type"], received.Headers["Accept"]));
    }

    [Theory]
    [InlineData("text/plain\r\nX-Injected: 1")]
    [InlineData("not a type")]
    public async Task InvalidAccept_Refused(string accept)
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url);

        Assert.Equal("plugin.request_refused", (await http.SendAsync(new PluginHttpRequest("api", "GET", "x", [], Accept: accept))).Error.Code);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Redirect_IsAnAnswerAndNotFollowed()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        await using PluginServer other = await PluginServer.StartAsync();
        server.Answer = context =>
        {
            context.Response.Redirect(other.Url.ToString());
            return Task.CompletedTask;
        };
        using var http = new HttpFixture(server.Url);

        Assert.Equal(302, (await http.GetAsync("x")).Value.Status);
        Assert.Empty(other.Requests);
    }

    [Fact]
    public async Task Cookies_AreNotKept()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        server.Answer = context =>
        {
            context.Response.Cookies.Append("session", "1");
            return Task.CompletedTask;
        };
        using var http = new HttpFixture(server.Url);

        await http.GetAsync("x");
        await http.GetAsync("x");

        Assert.All(server.Requests, request => Assert.False(request.Headers.ContainsKey("Cookie")));
    }

    [Fact]
    public async Task TooManyRequests_EndTheCall()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url);
        IPluginHttp call = http.Open();
        for (int i = 0; i < 20; i++)
            Assert.True((await call.SendAsync(new PluginHttpRequest("api", "GET", "x", []), Ct)).IsSuccess);

        Assert.Equal("plugin.limit", (await call.SendAsync(new PluginHttpRequest("api", "GET", "x", []), Ct)).Error.Code);
        Assert.Equal(20, server.Requests.Count);
        Assert.True((await http.GetAsync("x")).IsSuccess);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TooLargeResponse_EndsTheCall(bool withLength)
    {
        await using PluginServer server = await PluginServer.StartAsync();
        server.Answer = async context =>
        {
            context.Response.ContentLength = withLength ? 2000 : null;
            await context.Response.WriteAsync(new string('x', 2000));
        };
        using var http = new HttpFixture(server.Url) { Limits = PluginLimits.Default with { ResponseBytes = 1999 } };
        using var enough = new HttpFixture(server.Url) { Limits = PluginLimits.Default with { ResponseBytes = 2000 } };

        Result<PluginHttpResponse> result = await http.GetAsync("x");

        Assert.Equal(("plugin.limit", ErrorType.Failure), (result.Error.Code, result.Error.Type));
        Assert.Equal(2000, (await enough.GetAsync("x")).Value.Body.Length);
    }

    [Fact]
    public async Task SlowServer_IsUnavailable()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        server.Answer = context => Task.Delay(Timeout.Infinite, context.RequestAborted);
        using var http = new HttpFixture(server.Url) { Limits = PluginLimits.Default with { RequestTime = TimeSpan.FromMilliseconds(200) } };
        var watch = Stopwatch.StartNew();

        Assert.Equal(ErrorType.Unavailable, (await http.GetAsync("x")).Error.Type);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task CancelledTurn_AbortsTheRequest()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var turn = new CancellationTokenSource();
        var aborted = new TaskCompletionSource();
        server.Answer = async context =>
        {
            context.RequestAborted.Register(aborted.SetResult);
            await turn.CancelAsync();
            await aborted.Task;
        };
        using var http = new HttpFixture(server.Url);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ScriptRunner { RealHttp = http.Open() }.RunAsync("return marshal.http.get('api', 'x').status;", cancellationToken: turn.Token));
        await aborted.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }

    [Theory]
    [InlineData("GET", 503, 3)]
    [InlineData("GET", 429, 3)]
    [InlineData("GET", 404, 1)]
    [InlineData("POST", 503, 1)]
    public async Task OnlyGet_IsRetried(string method, int status, int requests)
    {
        await using PluginServer server = await PluginServer.StartAsync();
        server.Answer = context =>
        {
            context.Response.StatusCode = status;
            return Task.CompletedTask;
        };
        using var http = new HttpFixture(server.Url) { Methods = ["GET", "POST"] };

        Assert.Equal(status, (await http.SendAsync(new PluginHttpRequest("api", method, "x", []))).Value.Status);
        Assert.Equal(requests, server.Requests.Count);
    }

    [Fact]
    public async Task BrokenConnection_GetRetried()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        int calls = 0;
        server.Answer = context =>
        {
            if (++calls == 1)
                context.Abort();
            return Task.CompletedTask;
        };
        using var http = new HttpFixture(server.Url);

        Assert.Equal(200, (await http.GetAsync("x")).Value.Status);
        Assert.Equal(2, calls);
    }
}
