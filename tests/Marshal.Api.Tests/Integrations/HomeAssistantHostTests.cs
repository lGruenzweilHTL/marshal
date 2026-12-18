using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Satellites;
using Marshal.Abstractions.Tools;
using Marshal.Api.Tests.Http;
using Marshal.Integrations.HomeAssistant;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Integrations;

public sealed class HomeAssistantHostTests
{
    private static readonly Dictionary<string, string?> _ha = new()
    {
        ["ha:url"] = "http://127.0.0.1:1",
        ["ha:tokenSecret"] = "ha_token",
    };

    [Fact]
    public void Startup_TokenSecretMissing_FailsNamingReference()
    {
        using var factory = new MarshalApiFactory(new Dictionary<string, string?>(_ha));

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("ha.tokenSecret (ha_token)", StartupErrors.Flatten(error), StringComparison.Ordinal);
    }

    [Fact]
    public void Startup_UrlWithoutTokenSecret_Fails()
    {
        using var factory = new MarshalApiFactory(new Dictionary<string, string?> { ["ha:url"] = "http://127.0.0.1:1" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("ha.tokenSecret", StartupErrors.Flatten(error), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Configured_WiresResolverContextTimersAndTimeZone()
    {
        using var factory = new MarshalApiFactory(new Dictionary<string, string?>(_ha));
        await File.WriteAllTextAsync(Path.Combine(factory.SecretsDirectory, "ha_token"), "token\n", Ct);
        _ = factory.Server;
        IServiceProvider services = factory.Services;

        Assert.Contains(services.GetServices<IRiskTargetResolver>(), resolver => resolver is HaTargetResolver);
        Assert.IsType<HaAreaDirectory>(services.GetRequiredService<IAreaDirectory>());
        Assert.IsType<HomeAssistantTimeZoneSource>(services.GetRequiredService<IInstanceTimeZone>());
        Assert.Equal("token", services.GetRequiredService<Microsoft.Extensions.Options.IOptions<HomeAssistantOptions>>().Value.Token);
        ToolSnapshot tools = await services.GetRequiredService<IToolRegistry>().RefreshAsync(Ct);
        Assert.NotNull(tools.FindById(new ToolId("timers", "start")));
        Assert.NotNull(tools.FindById(new ToolId("places", "find")));
        Assert.NotNull(tools.FindById(new ToolId("places", "create_here")));

        Assert.Contains("homeassistant.disconnected", await HealthCodesAsync(factory), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NotConfigured_InertWithoutTimersOrConnection()
    {
        using var factory = new MarshalApiFactory();
        _ = factory.Server;

        ToolSnapshot tools = await factory.Services.GetRequiredService<IToolRegistry>().RefreshAsync(Ct);
        Assert.Null(tools.FindById(new ToolId("timers", "start")));
        Assert.Null(tools.FindById(new ToolId("places", "find")));
        Assert.Null(tools.FindById(new ToolId("places", "create_here")));
        Assert.Null(factory.Services.GetRequiredService<IHomeAssistantCache>().Current);
        Assert.DoesNotContain("homeassistant.disconnected", await HealthCodesAsync(factory), StringComparison.Ordinal);
    }

    private static async Task<string> HealthCodesAsync(MarshalApiFactory factory) =>
        await (await factory.ClientWithTokenAsync(Marshal.Abstractions.Tokens.ApiScopes.Admin)).GetStringAsync("/api/v1/system/health", Ct);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
}
