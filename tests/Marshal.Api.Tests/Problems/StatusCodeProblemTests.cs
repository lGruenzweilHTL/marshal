using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Tests.Auth;
using Marshal.Api.Tests.Http;
using Microsoft.Extensions.Hosting;

namespace Marshal.Api.Tests.Problems;

public sealed class StatusCodeProblemTests
{
    private const string Preferences = "/api/v1/me/preferences";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ProtectedEndpoint_Anonymous_Returns401ProblemWithCode()
    {
        using var factory = new MarshalApiFactory();

        HttpResponseMessage response = await factory.CreateClient().GetAsync("/api/v1/me", Ct);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "auth.unauthenticated");
    }

    [Fact]
    public async Task HumanEndpoint_WithAToken_Returns403ProblemWithCode()
    {
        using var factory = new MarshalApiFactory();
        HttpClient client = await factory.ClientWithTokenAsync(ApiScopes.Admin);

        HttpResponseMessage response = await client.GetAsync(Preferences, Ct);

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "auth.forbidden");
    }

    [Fact]
    public async Task WrongMethodOnAPageRoute_Returns405ProblemWithCode()
    {
        // /api paths never reach a 405 or 415: the /api fallback answers every unmatched route.
        using var factory = new MarshalApiFactory();

        HttpResponseMessage response = await factory.CreateClient().PostAsync("/runs/1", null, Ct);

        await AssertProblemAsync(response, HttpStatusCode.MethodNotAllowed, "request.method_not_allowed");
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task MalformedJsonBody_Returns400RequestInvalid(string environment)
    {
        (MarshalApiFactory factory, HttpClient client) = await SignedInAsync(environment);
        using (factory)
        {
            HttpResponseMessage response = await client.PutAsync(Preferences, new StringContent("{ not json", Encoding.UTF8, "application/json"), Ct);

            await AssertProblemAsync(response, HttpStatusCode.BadRequest, "request.invalid");
            Assert.DoesNotContain("JsonException", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ExpiredOrUnknownToken_Returns401WithErrorDescription()
    {
        using var factory = new MarshalApiFactory();
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "mt_not-a-real-token");

        HttpResponseMessage response = await client.GetAsync("/api/v1/me", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        string challenge = string.Join(" ", response.Headers.WwwAuthenticate.Select(value => value.ToString()));
        Assert.Contains("Bearer", challenge, StringComparison.Ordinal);
        Assert.Contains("error=\"invalid_token\"", challenge, StringComparison.Ordinal);
        Assert.Contains("error_description=\"", challenge, StringComparison.Ordinal);
        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "auth.unauthenticated");
    }

    [Fact]
    public async Task WithoutBuiltSpa_DeepLinkSaysTheWebAppIsNotBuilt()
    {
        using var factory = new MarshalApiFactory();

        HttpResponseMessage response = await factory.CreateClient().GetAsync("/runs/1", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal("spa.not_built", problem.GetProperty("code").GetString());
        Assert.Contains("web app", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    private static async Task<(MarshalApiFactory Factory, HttpClient Client)> SignedInAsync(string? environment = null)
    {
        Dictionary<string, string?> settings = AuthFactory.Local().ToSettings(0);
        var factory = new MarshalApiFactory(settings)
        {
            // The test host always starts as Development; the binder's behaviour on a bad body depends on the environment.
            TestServices = services =>
            {
                if (environment is not null && services.Single(service => service.ServiceType == typeof(IHostEnvironment)).ImplementationInstance is IHostEnvironment host)
                    host.EnvironmentName = environment;
            },
        };
        (HttpClient client, _) = await Browser.SignInAsync(factory, "user");
        return (factory, client);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }
}
