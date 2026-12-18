using System.Net;
using Marshal.Abstractions;
using Marshal.Integrations.Mail.Credentials;
using Microsoft.Extensions.Options;

namespace Marshal.Integrations.Mail.Tests.Credentials;

public sealed class OAuthTokenClientFailureTests
{
    private readonly FakeTokenEndpoint _tokens = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Token_EndpointReturnsArray_ReturnsCodedError()
    {
        _tokens.Raw(HttpStatusCode.OK, "[]");

        Result<OAuthTokens> result = await Refresh();

        Assert.Equal("mail.oauth_failed", result.Error.Code);
        Assert.Contains("not a JSON object", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Token_AccessTokenIsNotAString_ReturnsCodedError()
    {
        _tokens.Raw(HttpStatusCode.OK, """{"access_token": 42}""");

        Result<OAuthTokens> result = await Refresh();

        Assert.Equal("mail.oauth_failed", result.Error.Code);
    }

    [Fact]
    public async Task Token_ErrorFieldIsNotAString_ReturnsCodedErrorWithStatus()
    {
        _tokens.Raw(HttpStatusCode.BadRequest, """{"error": {"code": 7}}""");

        Result<OAuthTokens> result = await Refresh();

        Assert.Equal("mail.oauth_failed", result.Error.Code);
        Assert.Contains("HTTP 400", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Token_GatewayAnswersHtml_SaysHttpStatusAndNotJson()
    {
        _tokens.Raw(HttpStatusCode.BadGateway, "<html>Bad gateway</html>", "text/html");

        Result<OAuthTokens> result = await Refresh();

        Assert.Equal("mail.oauth_failed", result.Error.Code);
        Assert.Contains("HTTP 502", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("not JSON", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be reached", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Renew_ServerDown_ReturnsUnreachableNotAuthFailed()
    {
        _tokens.Throws(new HttpRequestException(HttpRequestError.ConnectionError, "connection refused"));

        Result<OAuthTokens> result = await Refresh();

        Assert.Equal("mail.oauth_failed", result.Error.Code);
        Assert.Contains("cannot be reached", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("ConnectionError", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_Timeout_SaysDidNotAnswer()
    {
        _tokens.Throws(new TaskCanceledException("timed out", new TimeoutException()));

        Result<OAuthTokens> result = await Refresh();

        Assert.Equal("mail.oauth_failed", result.Error.Code);
        Assert.Contains("did not answer in time", result.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Request_CallerCancels_StillThrows()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        _tokens.Throws(new TaskCanceledException("cancelled", null, cancelled.Token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Refresh(cancelled.Token));
    }

    private Task<Result<OAuthTokens>> Refresh(CancellationToken? token = null) =>
        new OAuthTokenClient(_tokens, Options.Create(new MailOAuthOptions { Google = new OAuthClientOptions { ClientId = "id", ClientSecret = "secret" } }))
            .RefreshAsync(OAuthPresets.Google, "refresh-1", token ?? Ct);
}
