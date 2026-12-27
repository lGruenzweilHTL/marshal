using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Tests.Http;

namespace Marshal.Api.Tests.Auth;

public sealed class AntiforgeryValidationTests : IAsyncLifetime
{
    private const string Login = "/api/v1/auth/local/login";

    private MarshalApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        _ = _factory.Server;
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Post_WithoutHeader_ReturnsTokenMissing()
    {
        HttpResponseMessage response = await Browser.Create(_factory, antiforgery: false).PostAsJsonAsync(Login, new { userName = "x", password = "y" }, Ct);

        await AssertProblemAsync(response, "auth.antiforgery_token_missing");
    }

    [Fact]
    public async Task Post_HeaderWithoutCookie_HttpOrigin_ReturnsCookieInsecure()
    {
        HttpResponseMessage response = await PostWithHeaderOnlyAsync("http://10.0.0.35:5173");

        await AssertProblemAsync(response, "auth.antiforgery_cookie_insecure");
    }

    [Fact]
    public async Task Post_HeaderWithoutCookie_HttpReferer_ReturnsCookieInsecure()
    {
        HttpResponseMessage response = await PostWithHeaderOnlyAsync(origin: null, referer: "http://10.0.0.35:5173/login");

        await AssertProblemAsync(response, "auth.antiforgery_cookie_insecure");
    }

    [Fact]
    public async Task Post_HeaderWithoutCookie_HttpsOrigin_ReturnsCookieMissing()
    {
        HttpResponseMessage response = await PostWithHeaderOnlyAsync("https://marshal.example");

        await AssertProblemAsync(response, "auth.antiforgery_cookie_missing");
    }

    [Fact]
    public async Task Post_TokenForOtherUser_ReturnsInvalid()
    {
        (HttpClient signedIn, _) = await Browser.SignInAsync(_factory, "user");
        string userName = (await signedIn.GetFromJsonAsync<JsonElement>("/api/v1/me", Ct)).GetProperty("displayName").GetString()!;
        HttpClient client = Browser.Create(_factory, antiforgery: false);
        string token = (await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/antiforgery", Ct)).GetProperty("token").GetString()!;
        using var first = new HttpRequestMessage(HttpMethod.Post, Login) { Content = JsonContent.Create(new { userName, password = Browser.Password }) };
        first.Headers.Add("X-XSRF-TOKEN", token);
        (await client.SendAsync(first, Ct)).EnsureSuccessStatusCode();

        // The token was issued before login, so it no longer matches the signed-in user.
        using var second = new HttpRequestMessage(HttpMethod.Post, Login) { Content = JsonContent.Create(new { userName, password = Browser.Password }) };
        second.Headers.Add("X-XSRF-TOKEN", token);
        HttpResponseMessage response = await client.SendAsync(second, Ct);

        await AssertProblemAsync(response, "auth.antiforgery_invalid");
    }

    [Fact]
    public async Task Post_OverPlainHttp_StillReturnsHttpsRequired()
    {
        HttpResponseMessage response = await _factory.CreateClient().PostAsJsonAsync(Login, new { userName = "x", password = "y" }, Ct);

        await AssertProblemAsync(response, "auth.https_required");
        Assert.Contains("trustForwardedHeaders", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AntiforgeryToken_OverPlainHttp_Returns400HttpsRequired()
    {
        HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/v1/auth/antiforgery", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("auth.https_required", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Post_ForwardedAsHttpsByTheProxy_PassesTheHttpsCheck()
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        HttpResponseMessage response = await client.PostAsJsonAsync(Login, new { userName = "x", password = "y" }, Ct);

        await AssertProblemAsync(response, "auth.antiforgery_token_missing");
    }

    public static TheoryData<string> AuthEndpointsWithoutLogin => new()
    {
        "/api/v1/auth/local/setup",
        "/api/v1/auth/local/login",
        "/api/v1/auth/local/passkey/options",
        "/api/v1/auth/local/passkey",
    };

    // The passkey endpoints are not in this list: they refuse every token before the checks here run.
    public static TheoryData<string> AuthEndpointsWithLogin => new()
    {
        "/api/v1/auth/logout",
    };

    [Theory]
    [MemberData(nameof(AuthEndpointsWithoutLogin))]
    public async Task AuthEndpoint_MadeUpBearerHeaderOverPlainHttp_IsStillHttpsRequired(string path)
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", "x");

        HttpResponseMessage response = await client.PostAsJsonAsync(path, new { userName = "x", password = "y" }, Ct);

        await AssertProblemAsync(response, "auth.https_required");
    }

    [Theory]
    [MemberData(nameof(AuthEndpointsWithLogin))]
    public async Task AuthEndpoint_ValidTokenOverPlainHttp_IsStillHttpsRequired(string path)
    {
        HttpClient client = await _factory.ClientWithTokenAsync(ApiScopes.Admin);

        HttpResponseMessage response = await client.PostAsJsonAsync(path, new { }, Ct);

        await AssertProblemAsync(response, "auth.https_required");
    }

    [Theory]
    [MemberData(nameof(AuthEndpointsWithoutLogin))]
    public async Task AuthEndpoint_MadeUpBearerHeaderOverHttps_NeedsTheAntiforgeryToken(string path)
    {
        HttpClient client = Browser.Create(_factory, antiforgery: false);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "x");

        HttpResponseMessage response = await client.PostAsJsonAsync(path, new { userName = "x", password = "y" }, Ct);

        await AssertProblemAsync(response, "auth.antiforgery_token_missing");
    }

    [Theory]
    [MemberData(nameof(AuthEndpointsWithLogin))]
    public async Task AuthEndpoint_ValidTokenOverHttps_NeedsTheAntiforgeryToken(string path)
    {
        HttpClient client = Browser.Create(_factory, antiforgery: false);
        client.DefaultRequestHeaders.Authorization = new("Bearer", await _factory.CreateTokenAsync(ApiScopes.Admin));

        HttpResponseMessage response = await client.PostAsJsonAsync(path, new { }, Ct);

        await AssertProblemAsync(response, "auth.antiforgery_token_missing");
    }

    [Theory]
    [InlineData("/api/v1/auth/local/passkeys/creation-options")]
    [InlineData("/api/v1/auth/local/passkeys")]
    public async Task PasskeyEndpoint_SessionWithoutHeader_NeedsTheAntiforgeryToken(string path)
    {
        (HttpClient client, _) = await Browser.SignInAsync(_factory, "user");
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(new { }) };
        request.Headers.Add(Browser.SkipAntiforgery, "1");

        HttpResponseMessage response = await client.SendAsync(request, Ct);

        await AssertProblemAsync(response, "auth.antiforgery_token_missing");
    }

    private async Task<HttpResponseMessage> PostWithHeaderOnlyAsync(string? origin, string? referer = null)
    {
        HttpClient client = _factory.CreateDefaultClient(new Uri(Browser.Origin));
        using var request = new HttpRequestMessage(HttpMethod.Post, Login) { Content = JsonContent.Create(new { userName = "x", password = "y" }) };
        request.Headers.Add("X-XSRF-TOKEN", "token-without-cookie");
        if (origin is not null)
            request.Headers.Add("Origin", origin);
        if (referer is not null)
            request.Headers.Add("Referer", referer);
        return await client.SendAsync(request, Ct);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }
}
