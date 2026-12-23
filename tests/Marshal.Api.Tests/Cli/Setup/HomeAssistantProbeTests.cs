using Marshal.Api.Cli.Setup;
using Microsoft.AspNetCore.Builder;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class HomeAssistantProbeTests
{
    private const string Token = "ha-token-value";

    private static SetupDraft Draft(string url = "http://ha.test:8123", string token = Token) =>
        new() { HaUrl = url, Secrets = new Dictionary<string, string> { ["ha_token"] = token } };

    private static Task<FakeSetupServer> Server(bool isAdmin = true, int mcpStatus = 405, string? tokenAccepted = Token, bool https = false) =>
        FakeSetupServer.StartAsync(app =>
        {
            app.MapGet("/api/config", context => context.Request.Headers.Authorization == $"Bearer {tokenAccepted}"
                ? FakeSetupServer.Json(context, new { time_zone = "Europe/Vienna", version = "2026.12.3" })
                : FakeSetupServer.Json(context, new { message = "secret text of the server" }, 401));
            FakeSetupServer.MapHomeAssistantSocket(app, Token, isAdmin);
            app.MapGet("/api/mcp/assist", context =>
            {
                context.Response.StatusCode = mcpStatus;
                return Task.CompletedTask;
            });
        }, https);

    private static HomeAssistantProbe Probe(HttpMessageHandler handler) => new(new SetupHttp(handler));

    [Fact]
    public async Task EverythingRight_IsOk_ReadsTheTimeZone_AndAsksEachThingOnce()
    {
        await using FakeSetupServer server = await Server();

        ProbeResult result = await Probe(server.Handler).ProbeAsync(Draft(), CancellationToken.None);

        Assert.Equal(ProbeStatus.Ok, result.Status);
        Assert.Equal("Europe/Vienna", result.TimeZone);
        Assert.Equal(["GET /api/config", "GET /api/websocket", "GET /api/mcp/assist"], server.Requests);
    }

    [Fact]
    public async Task BadToken_IsAWarningAndStopsAfterOneRequest()
    {
        await using FakeSetupServer server = await Server(tokenAccepted: "other");

        ProbeResult result = await Probe(server.Handler).ProbeAsync(Draft(), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains("token", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["GET /api/config"], server.Requests);
        Assert.DoesNotContain("secret text of the server", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TokenOfAUserWithoutAdminRights_NamesTheAdministrator_AndStillReadsTheTimeZone()
    {
        await using FakeSetupServer server = await Server(isAdmin: false);

        ProbeResult result = await Probe(server.Handler).ProbeAsync(Draft(), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains("administrator", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Europe/Vienna", result.TimeZone);
    }

    [Fact]
    public async Task MissingMcpIntegration_IsAWarningThatNamesTheIntegration()
    {
        await using FakeSetupServer server = await Server(mcpStatus: 404);

        ProbeResult result = await Probe(server.Handler).ProbeAsync(Draft(), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains("\"Model Context Protocol\"", result.Message, StringComparison.Ordinal);
        Assert.Contains("\"Model Context Protocol Server\"", result.Message, StringComparison.Ordinal);
        Assert.Contains("Settings, Devices & services", result.Message, StringComparison.Ordinal);
        Assert.Contains("/api/mcp/assist", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SelfSignedCertificate_SuggestsTheHttpAddress()
    {
        await using FakeSetupServer server = await Server(https: true);

        ProbeResult result = await Probe(server.Handler).ProbeAsync(Draft("https://ha.test:8123"), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains("certificate", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("http://", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreachable_IsAWarning_WithoutRetryingByItself()
    {
        ProbeResult result = await Probe(FakeSetupServer.Closed()).ProbeAsync(Draft(), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains("ha.test", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(".local", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DotLocalName_ExplainsThatContainersCannotResolveItAndAsksForTheIpAddress()
    {
        ProbeResult result = await Probe(FakeSetupServer.Closed()).ProbeAsync(Draft("http://homeassistant.local:8123"), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
        Assert.Contains(".local", result.Message, StringComparison.Ordinal);
        Assert.Contains("IP address", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASlowServer_EndsWithinTheTimeout()
    {
        await using FakeSetupServer server = await FakeSetupServer.StartAsync(app => app.MapGet("/api/config", async context =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), context.RequestAborted);
        }));
        var probe = new HomeAssistantProbe(new SetupHttp(server.Handler) { Timeout = TimeSpan.FromMilliseconds(300) });

        ProbeResult result = await probe.ProbeAsync(Draft(), CancellationToken.None);

        Assert.Equal(ProbeStatus.Warning, result.Status);
    }
}
