using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Tests.Http;
using Marshal.Data.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Auth;

public sealed class PasskeyManagementTests : IAsyncLifetime
{
    private const string Passkeys = "/api/v1/auth/local/passkeys";

    private const string CreationOptions = Passkeys + "/creation-options";

    private MarshalApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _factory = await AuthFactory.CreateAsync(AuthFactory.Local());

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Theory]
    [InlineData(ApiScopes.ConversationWrite)]
    [InlineData(ApiScopes.Admin)]
    public async Task Register_TokenWithMatchingAntiforgeryToken_Returns403AndStoresNothing(string scope)
    {
        await SetupAsync();
        HttpClient client = await TokenClientAsync(scope);
        using FakeAuthenticator authenticator = Authenticator();

        HttpResponseMessage options = await client.PostAsync(CreationOptions, null, Ct);
        string body = await options.Content.ReadAsStringAsync(Ct);
        // A token that got options must still not be able to store the passkey.
        HttpResponseMessage registered = await client.PostAsJsonAsync(Passkeys,
            new { credentialJson = options.IsSuccessStatusCode ? authenticator.Create(body) : "{}", name = "stolen" }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, options.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, registered.StatusCode);
        Assert.Equal(0, await PasskeyCountAsync());
    }

    [Fact]
    public async Task ListAndRemove_Token_Returns403()
    {
        HttpClient browser = await SetupAsync();
        using FakeAuthenticator authenticator = Authenticator();
        await RegisterAsync(browser, authenticator, "phone");
        string id = await OnlyIdAsync(browser);
        HttpClient client = await TokenClientAsync(ApiScopes.Admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Passkeys, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"{Passkeys}/{id}", Ct)).StatusCode);
        Assert.Equal(1, await PasskeyCountAsync());
    }

    [Fact]
    public async Task List_Anonymous_Returns401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await Browser.Create(_factory).GetAsync(Passkeys, Ct)).StatusCode);

    [Fact]
    public async Task List_ReturnsIdNameAndCreationTime()
    {
        HttpClient browser = await SetupAsync();
        using FakeAuthenticator authenticator = Authenticator();
        await RegisterAsync(browser, authenticator, "phone");

        JsonElement passkey = Assert.Single((await browser.GetFromJsonAsync<JsonElement>(Passkeys, Ct)).EnumerateArray());

        Assert.NotEmpty(passkey.GetProperty("id").GetString()!);
        Assert.Equal("phone", passkey.GetProperty("name").GetString());
        Assert.InRange(passkey.GetProperty("createdAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));
    }

    [Fact]
    public async Task Remove_WithAPassword_RemovedPasskeyCannotSignIn()
    {
        HttpClient browser = await SetupAsync();
        using FakeAuthenticator authenticator = Authenticator();
        await RegisterAsync(browser, authenticator, "phone");

        HttpResponseMessage removed = await browser.DeleteAsync($"{Passkeys}/{await OnlyIdAsync(browser)}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(0, await PasskeyCountAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await PasskeyLoginAsync(authenticator)).StatusCode);
    }

    [Fact]
    public async Task Remove_LastWayToSignIn_Returns409AndKeepsIt()
    {
        HttpClient browser = await SetupAsync();
        using FakeAuthenticator authenticator = Authenticator();
        await RegisterAsync(browser, authenticator, "phone");
        string id = await OnlyIdAsync(browser);
        await ChangeUserAsync((users, user) => users.RemovePasswordAsync(user));

        HttpResponseMessage response = await browser.DeleteAsync($"{Passkeys}/{id}", Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("auth.last_credential", (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
        Assert.Equal(1, await PasskeyCountAsync());
    }

    [Fact]
    public async Task Remove_WithoutPasswordButAnotherPasskey_Removes()
    {
        HttpClient browser = await SetupAsync();
        using FakeAuthenticator first = Authenticator();
        using FakeAuthenticator second = Authenticator();
        await RegisterAsync(browser, first, "phone");
        string id = await OnlyIdAsync(browser);
        await RegisterAsync(browser, second, "laptop");
        await ChangeUserAsync((users, user) => users.RemovePasswordAsync(user));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync($"{Passkeys}/{id}", Ct)).StatusCode);
        Assert.Equal(1, await PasskeyCountAsync());
    }

    [Fact]
    public async Task Remove_WithoutPasswordButExternalLogin_Removes()
    {
        HttpClient browser = await SetupAsync();
        using FakeAuthenticator authenticator = Authenticator();
        await RegisterAsync(browser, authenticator, "phone");
        string id = await OnlyIdAsync(browser);
        await ChangeUserAsync((users, user) => users.RemovePasswordAsync(user));
        await ChangeUserAsync((users, user) => users.AddLoginAsync(user, new UserLoginInfo("authentik", "subject", "Authentik")));

        Assert.Equal(HttpStatusCode.NoContent, (await browser.DeleteAsync($"{Passkeys}/{id}", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("AAAA")]
    [InlineData("not%20base64!")]
    public async Task Remove_UnknownId_Returns404(string id)
    {
        HttpClient browser = await SetupAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await browser.DeleteAsync($"{Passkeys}/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Remove_AnotherUsersPasskey_Returns404()
    {
        HttpClient owner = await SetupAsync();
        using FakeAuthenticator authenticator = Authenticator();
        await RegisterAsync(owner, authenticator, "phone");
        string id = await OnlyIdAsync(owner);
        (HttpClient other, _) = await Browser.SignInAsync(_factory, "user");

        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync($"{Passkeys}/{id}", Ct)).StatusCode);
        Assert.Equal("[]", await other.GetStringAsync(Passkeys, Ct));
    }

    private static FakeAuthenticator Authenticator() => new("https://localhost", "localhost");

    private async Task<HttpClient> SetupAsync()
    {
        HttpClient client = Browser.Create(_factory);
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/auth/local/setup",
            new { userName = "lukas", displayName = "Lukas G", password = Browser.Password, setupCode = await SetupCodes.IssueAsync(_factory) }, Ct);
        response.EnsureSuccessStatusCode();
        return client;
    }

    // Fetches the antiforgery token with the bearer header, so it matches the token principal.
    private async Task<HttpClient> TokenClientAsync(string scope)
    {
        HttpClient client = Browser.Create(_factory, antiforgery: false);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await _factory.CreateTokenAsync(scope));
        JsonElement antiforgery = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/antiforgery", Ct);
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", antiforgery.GetProperty("token").GetString());
        return client;
    }

    private static async Task RegisterAsync(HttpClient browser, FakeAuthenticator authenticator, string name)
    {
        string options = await (await browser.PostAsync(CreationOptions, null, Ct)).Content.ReadAsStringAsync(Ct);
        HttpResponseMessage registered = await browser.PostAsJsonAsync(Passkeys, new { credentialJson = authenticator.Create(options), name }, Ct);
        Assert.True(registered.StatusCode == HttpStatusCode.NoContent, await registered.Content.ReadAsStringAsync(Ct));
    }

    private async Task<HttpResponseMessage> PasskeyLoginAsync(FakeAuthenticator authenticator)
    {
        HttpClient browser = Browser.Create(_factory);
        string options = await (await browser.PostAsJsonAsync("/api/v1/auth/local/passkey/options", new { }, Ct)).Content.ReadAsStringAsync(Ct);
        return await browser.PostAsJsonAsync("/api/v1/auth/local/passkey", new { credentialJson = authenticator.Get(options) }, Ct);
    }

    private static async Task<string> OnlyIdAsync(HttpClient browser) =>
        Assert.Single((await browser.GetFromJsonAsync<JsonElement>(Passkeys, Ct)).EnumerateArray()).GetProperty("id").GetString()!;

    private async Task<int> PasskeyCountAsync()
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        UserManager<User> users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        return (await users.GetPasskeysAsync(await OwnerAsync(users))).Count;
    }

    private async Task ChangeUserAsync(Func<UserManager<User>, User, Task<IdentityResult>> change)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        UserManager<User> users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        IdentityResult result = await change(users, await OwnerAsync(users));
        Assert.True(result.Succeeded, string.Join(" ", result.Errors.Select(error => error.Description)));
    }

    private async Task<User> OwnerAsync(UserManager<User> users)
    {
        OwnerId owner = await _factory.Services.GetRequiredService<IInstanceOwner>().GetAsync(Ct);
        return (await users.FindByIdAsync(owner.ToString()))!;
    }
}
