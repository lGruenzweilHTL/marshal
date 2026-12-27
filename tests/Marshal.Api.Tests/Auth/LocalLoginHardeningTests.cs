using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Api.Tests.Http;
using Marshal.Data.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Marshal.Api.Tests.Auth;

public sealed class LocalLoginHardeningTests
{
    private const string Password = Browser.Password;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_BeyondTheLimit_Returns429WithRetryAfter()
    {
        await using MarshalApiFactory factory = await FactoryAsync(limit: 3);
        HttpClient client = Browser.Create(factory);

        for (int attempt = 0; attempt < 3; attempt++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, "nobody", "wrong")).StatusCode);
        HttpResponseMessage limited = await LoginAsync(client, "nobody", "wrong");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("application/problem+json", limited.Content.Headers.ContentType?.MediaType);
        Assert.Equal("auth.rate_limited", (await limited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.InRange(int.Parse(limited.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture), 1, 60);
    }

    [Fact]
    public async Task Login_OtherAddressBehindTheProxy_HasItsOwnLimit()
    {
        await using MarshalApiFactory factory = await FactoryAsync(limit: 1);
        HttpClient client = Browser.Create(factory);
        await LoginAsync(client, "nobody", "wrong", from: "203.0.113.5");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(client, "nobody", "wrong", from: "203.0.113.5")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, "nobody", "wrong", from: "203.0.113.6")).StatusCode);
    }

    [Fact]
    public async Task Login_UnknownUser_StillVerifiesAPasswordHash()
    {
        var hasher = new CountingHasher();
        await using MarshalApiFactory factory = await FactoryAsync(hasher: hasher);

        HttpResponseMessage response = await LoginAsync(Browser.Create(factory), "nobody", "wrong");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(1, hasher.Verifications);
    }

    [Fact]
    public async Task Login_UntilAndAfterTheLockout_AnswersLikeAnUnknownUser()
    {
        await using MarshalApiFactory factory = await FactoryAsync();
        HttpClient client = Browser.Create(factory);
        await SetupAsync(factory, client);

        for (int attempt = 0; attempt < 7; attempt++)
        {
            HttpResponseMessage known = await LoginAsync(client, "lukas", "wrong");
            HttpResponseMessage unknown = await LoginAsync(client, "nobody", "wrong");

            Assert.Equal(HttpStatusCode.Unauthorized, known.StatusCode);
            Assert.Equal(await ProblemAsync(unknown), await ProblemAsync(known));
            Assert.False(known.Headers.Contains("Retry-After"));
        }
    }

    [Fact]
    public async Task Login_LockedOutAccount_RejectsTheRightPasswordToo()
    {
        await using MarshalApiFactory factory = await FactoryAsync();
        HttpClient client = Browser.Create(factory);
        await SetupAsync(factory, client);
        for (int attempt = 0; attempt < 5; attempt++)
            await LoginAsync(client, "lukas", "wrong");

        HttpResponseMessage locked = await LoginAsync(client, "lukas", Password);

        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal("auth.invalid_credentials", (await ProblemAsync(locked)).Code);
        Assert.False(locked.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? cookies) && cookies.Any(cookie => cookie.StartsWith("marshal_session=", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Login_LockedOutAccount_StillVerifiesOnePasswordHash()
    {
        var hasher = new CountingHasher();
        await using MarshalApiFactory factory = await FactoryAsync(hasher: hasher);
        HttpClient client = Browser.Create(factory);
        await SetupAsync(factory, client);
        for (int attempt = 0; attempt < 5; attempt++)
            await LoginAsync(client, "lukas", "wrong");
        int before = hasher.Verifications;

        await LoginAsync(client, "lukas", "wrong");

        Assert.Equal(before + 1, hasher.Verifications);
    }

    [Fact]
    public async Task PasskeyLogin_WhileLockedOut_SignsIn()
    {
        await using MarshalApiFactory factory = await FactoryAsync();
        HttpClient owner = Browser.Create(factory);
        await SetupAsync(factory, owner);
        using var authenticator = new FakeAuthenticator("https://localhost", "localhost");
        string creation = await (await owner.PostAsync("/api/v1/auth/local/passkeys/creation-options", null, Ct)).Content.ReadAsStringAsync(Ct);
        (await owner.PostAsJsonAsync("/api/v1/auth/local/passkeys", new { credentialJson = authenticator.Create(creation) }, Ct)).EnsureSuccessStatusCode();
        for (int attempt = 0; attempt < 5; attempt++)
            await LoginAsync(owner, "lukas", "wrong");

        HttpClient browser = Browser.Create(factory);
        string request = await (await browser.PostAsJsonAsync("/api/v1/auth/local/passkey/options", new { }, Ct)).Content.ReadAsStringAsync(Ct);
        HttpResponseMessage login = await browser.PostAsJsonAsync("/api/v1/auth/local/passkey", new { credentialJson = authenticator.Get(request) }, Ct);

        Assert.True(login.StatusCode == HttpStatusCode.NoContent, await login.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/me", Ct)).StatusCode);
    }

    private static async Task<(string? Code, string? Title, string? Detail)> ProblemAsync(HttpResponseMessage response)
    {
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        return (problem.GetProperty("code").GetString(), problem.GetProperty("title").GetString(), problem.GetProperty("detail").GetString());
    }

    private static async Task<MarshalApiFactory> FactoryAsync(int limit = 1000, CountingHasher? hasher = null)
    {
        MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        factory.Settings["auth:loginAttemptsPerMinute"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (hasher is not null)
        {
            factory.TestServices = services =>
            {
                services.RemoveAll<IPasswordHasher<User>>();
                services.AddSingleton<IPasswordHasher<User>>(hasher);
            };
        }

        return factory;
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string userName, string password, string? from = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/local/login") { Content = JsonContent.Create(new { userName, password }) };
        if (from is not null)
            request.Headers.Add("X-Forwarded-For", from);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<HttpResponseMessage> SetupAsync(MarshalApiFactory factory, HttpClient client) =>
        await client.PostAsJsonAsync("/api/v1/auth/local/setup", new { userName = "lukas", displayName = "Lukas G", password = Password, setupCode = await SetupCodes.IssueAsync(factory) }, Ct);

    private sealed class CountingHasher : PasswordHasher<User>
    {
        private int _verifications;

        public int Verifications => _verifications;

        public override PasswordVerificationResult VerifyHashedPassword(User user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref _verifications);
            return base.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }
}
