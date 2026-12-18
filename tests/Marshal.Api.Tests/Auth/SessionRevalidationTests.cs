using System.Net;
using Marshal.Abstractions.Identity;
using Marshal.Api.Tests.Http;
using Marshal.Data.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Api.Tests.Auth;

public sealed class SessionRevalidationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private MarshalApiFactory _factory = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        _factory.TestServices = services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(_time);
        };
    }

    public async ValueTask DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Session_NothingChanged_StaysSignedInAfterTheInterval()
    {
        (HttpClient browser, _) = await Browser.SignInAsync(_factory, "user");

        _time.Advance(TimeSpan.FromSeconds(31));

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task Session_DemotedUser_LosesAccessAfterTheInterval()
    {
        (HttpClient browser, OwnerId user) = await Browser.SignInAsync(_factory, "admin");
        await browser.GetAsync("/api/v1/me", Ct); // the first request checks the user and starts the interval
        await ChangeAsync(user, async (users, account) => Check(await users.RemoveFromRoleAsync(account, "admin")));

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/v1/me", Ct)).StatusCode);
        _time.Advance(TimeSpan.FromSeconds(31));

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/v1/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task Session_LockedOutUser_LosesAccessAfterTheInterval()
    {
        (HttpClient browser, OwnerId user) = await Browser.SignInAsync(_factory, "user");
        await browser.GetAsync("/api/v1/me", Ct); // the first request checks the user and starts the interval
        await ChangeAsync(user, async (users, account) => Check(await users.SetLockoutEndDateAsync(account, DateTimeOffset.UtcNow.AddHours(1))));

        _time.Advance(TimeSpan.FromSeconds(31));

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/v1/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task Session_DeletedUser_LosesAccessAfterTheInterval()
    {
        (HttpClient browser, OwnerId user) = await Browser.SignInAsync(_factory, "user");
        await browser.GetAsync("/api/v1/me", Ct); // the first request checks the user and starts the interval
        await ChangeAsync(user, async (users, account) => Check(await users.DeleteAsync(account)));

        _time.Advance(TimeSpan.FromSeconds(31));

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/v1/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task Session_Rejected_DeletesTheSessionCookie()
    {
        (HttpClient browser, OwnerId user) = await Browser.SignInAsync(_factory, "user");
        await browser.GetAsync("/api/v1/me", Ct); // the first request checks the user and starts the interval
        await ChangeAsync(user, async (users, account) => Check(await users.DeleteAsync(account)));
        _time.Advance(TimeSpan.FromSeconds(31));

        HttpResponseMessage response = await browser.GetAsync("/api/v1/me", Ct);

        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("marshal_session=;", StringComparison.Ordinal));
    }

    private async Task ChangeAsync(OwnerId user, Func<UserManager<User>, User, Task> change)
    {
        using IServiceScope scope = _factory.Services.CreateScope();
        UserManager<User> users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        await change(users, (await users.FindByIdAsync(user.ToString()))!);
    }

    private static void Check(IdentityResult result) => Assert.True(result.Succeeded, string.Join(" ", result.Errors.Select(error => error.Description)));
}
