using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Abstractions.Identity;
using Marshal.Api.Tests.Http;
using Marshal.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Marshal.Api.Tests.Auth;

public sealed class SetupCodeApiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Setup_WithoutCode_IsRefusedAndTheOwnerStaysUnclaimed()
    {
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        await SetupCodes.IssueAsync(factory);

        HttpResponseMessage response = await SetupAsync(Browser.Create(factory), code: null);

        await AssertProblemAsync(response, "auth.setup_code_required");
        Assert.Equal(HttpStatusCode.OK, (await Browser.Create(factory).GetAsync("/api/v1/auth/local/setup", Ct)).StatusCode);
    }

    [Fact]
    public async Task Setup_EmptyCode_CountsAsMissing()
    {
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        await SetupCodes.IssueAsync(factory);

        await AssertProblemAsync(await SetupAsync(Browser.Create(factory), code: "  "), "auth.setup_code_required");
    }

    [Fact]
    public async Task Setup_WrongCode_IsRefused()
    {
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        string code = await SetupCodes.IssueAsync(factory);
        string wrong = code[..9] + (code[9] == 'A' ? 'B' : 'A');

        HttpResponseMessage response = await SetupAsync(Browser.Create(factory), wrong);

        await AssertProblemAsync(response, "auth.setup_code_invalid");
        Assert.Equal(HttpStatusCode.OK, (await Browser.Create(factory).GetAsync("/api/v1/auth/local/setup", Ct)).StatusCode);
    }

    [Fact]
    public async Task Setup_NoCodeWasEverCreated_AnyCodeIsInvalid()
    {
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        _ = factory.Server;

        await AssertProblemAsync(await SetupAsync(Browser.Create(factory), "ABCDEFGHJK"), "auth.setup_code_invalid");
    }

    [Fact]
    public async Task Setup_OldCodeAfterANewOne_IsInvalid()
    {
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        string old = await SetupCodes.IssueAsync(factory);
        string current = await SetupCodes.IssueAsync(factory);

        await AssertProblemAsync(await SetupAsync(Browser.Create(factory), old), "auth.setup_code_invalid");
        Assert.Equal(HttpStatusCode.NoContent, (await SetupAsync(Browser.Create(factory), current)).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Setup_RightCode_ClaimsTheOwnerOnceAndDeletesTheHash(bool typedByHand)
    {
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        string code = await SetupCodes.IssueAsync(factory);
        string sent = typedByHand ? $" {code[..5].ToLowerInvariant()}-{code[5..]} " : code;

        HttpResponseMessage response = await SetupAsync(Browser.Create(factory), sent);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Null(await OwnerHashAsync(factory));
        Assert.Equal(HttpStatusCode.NotFound, (await SetupAsync(Browser.Create(factory), code, userName: "mallory")).StatusCode);
    }

    [Fact]
    public async Task Setup_WrongCodes_CountForTheLoginRateLimit()
    {
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        factory.Settings["auth:loginAttemptsPerMinute"] = "3";
        await SetupCodes.IssueAsync(factory);
        HttpClient client = Browser.Create(factory);

        for (int attempt = 0; attempt < 3; attempt++)
            await AssertProblemAsync(await SetupAsync(client, "AAAAAAAAAA"), "auth.setup_code_invalid");
        HttpResponseMessage limited = await SetupAsync(client, "AAAAAAAAAA");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.Equal("auth.rate_limited", (await limited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task TheCode_IsNeverLogged()
    {
        var logs = new CapturedLogs();
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        factory.TestServices = services => services.AddSingleton<ILoggerProvider>(logs);
        string code = await SetupCodes.IssueAsync(factory);

        await SetupAsync(Browser.Create(factory), "ZZZZZZZZZZ");
        await SetupAsync(Browser.Create(factory), null);
        await SetupAsync(Browser.Create(factory), code);

        Assert.NotEmpty(logs.Entries);
        Assert.DoesNotContain(logs.Entries, entry => entry.Contains(code, StringComparison.OrdinalIgnoreCase) || entry.Contains("ZZZZZZZZZZ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Startup_UnclaimedOwner_LogsTheCommandButNoCode()
    {
        var logs = new CapturedLogs();
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Local());
        factory.TestServices = services => services.AddSingleton<ILoggerProvider>(logs);
        _ = factory.Server;

        string entry = Assert.Single(logs.Entries, line => line.Contains("setup-code", StringComparison.Ordinal));
        Assert.StartsWith("Information:", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Startup_OnlyOidc_LogsNothingAboutTheCode()
    {
        var logs = new CapturedLogs();
        await using MarshalApiFactory factory = await AuthFactory.CreateAsync(AuthFactory.Oidc("authentik", "Authentik"));
        factory.TestServices = services => services.AddSingleton<ILoggerProvider>(logs);
        _ = factory.Server;

        Assert.DoesNotContain(logs.Entries, line => line.Contains("setup-code", StringComparison.Ordinal));
    }

    private static Task<HttpResponseMessage> SetupAsync(HttpClient client, string? code, string userName = "lukas") =>
        client.PostAsJsonAsync("/api/v1/auth/local/setup", new { userName, displayName = "Lukas G", password = Browser.Password, setupCode = code }, Ct);

    private static async Task AssertProblemAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
    }

    private static async Task<string?> OwnerHashAsync(MarshalApiFactory factory)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        OwnerId owner = await scope.ServiceProvider.GetRequiredService<IInstanceOwner>().GetAsync(Ct);
        await using MarshalDbContext db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<MarshalDbContext>>().CreateDbContextAsync(Ct);
        return await db.Users.Where(user => user.Id == owner).Select(user => user.SetupCodeHash).SingleAsync(Ct);
    }
}
