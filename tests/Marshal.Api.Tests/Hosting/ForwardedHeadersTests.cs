using System.Net;
using System.Net.Http.Json;
using Marshal.Abstractions.Health;
using Marshal.Api.Hosting;
using Marshal.Api.Tests.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Tests.Hosting;

public sealed class ForwardedHeadersTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ForwardedProto_FromLoopback_IsHonoured()
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Loopback);

        Assert.Contains("auth.antiforgery_", await LoginBodyAsync(factory), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForwardedProto_FromAnotherAddress_IsIgnored()
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Parse("10.0.0.9"));

        Assert.Contains("auth.https_required", await LoginBodyAsync(factory), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForwardedProto_FromConfiguredNetwork_IsHonoured()
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Parse("10.0.0.9"), new() { ["http:trustedProxies:0"] = "10.0.0.0/24" });

        Assert.Contains("auth.antiforgery_", await LoginBodyAsync(factory), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForwardedProto_FromConfiguredSingleAddress_IsHonoured()
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Parse("172.18.0.2"), new() { ["http:trustedProxies:0"] = "172.18.0.2" });

        Assert.Contains("auth.antiforgery_", await LoginBodyAsync(factory), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ForwardedProto_NotTrusted_IsIgnoredEvenFromLoopback()
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Loopback, new() { ["http:trustForwardedHeaders"] = "false" });

        Assert.Contains("auth.https_required", await LoginBodyAsync(factory), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("10.0.0.0/33")]
    [InlineData("")]
    public void Validator_BadEntry_NamesTheKey(string entry)
    {
        ValidateOptionsResult result = new HttpOptionsValidator().Validate(null, new HttpOptions { TrustedProxies = ["10.0.0.0/8", entry] });

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, failure => failure.StartsWith("http.trustedProxies[1]", StringComparison.Ordinal));
    }

    [Fact]
    public void Validator_AddressesAndNetworks_Pass() =>
        Assert.True(new HttpOptionsValidator().Validate(null, new HttpOptions { TrustedProxies = ["10.0.0.0/8", "172.18.0.2", "fd00::/8", "::1"] }).Succeeded);

    [Fact]
    public void Startup_BadTrustedProxy_IsReported()
    {
        using var factory = new MarshalApiFactory(new() { ["http:trustedProxies:0"] = "banana" });

        Exception error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(StartupErrors.Reported(error).Errors, reported => reported.Key == "http.trustedProxies[0]");
    }

    [Fact]
    public async Task Health_NoForwardedHeadersSeen_DoesNotWarn()
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Parse("10.0.0.9"), new() { ["http:trustedProxies:0"] = null });
        await PingAsync(factory, withForwardedHeaders: false);

        Assert.DoesNotContain(await WarningsAsync(factory), warning => warning.Code == "http.forwarded_headers_unconfigured");
    }

    [Theory]
    [InlineData("X-Forwarded-For", "203.0.113.5")]
    [InlineData("X-Forwarded-Proto", "https")]
    [InlineData("X-Forwarded-Host", "marshal.example.com")]
    public async Task Health_ForwardedHeaderFromUntrustedPeer_WarnsNamingPeerAndKey(string header, string value)
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Parse("10.0.0.9"), new() { ["http:trustedProxies:0"] = null });
        await PingAsync(factory, header, value);

        HealthWarning warning = Assert.Single(await WarningsAsync(factory), warning => warning.Code == "http.forwarded_headers_unconfigured");
        Assert.Contains("10.0.0.9", warning.Message.En, StringComparison.Ordinal);
        Assert.Contains("http.trustedProxies", warning.Message.En, StringComparison.Ordinal);
        Assert.Contains("10.0.0.9", warning.Message.De, StringComparison.Ordinal);
        Assert.DoesNotContain(value, warning.Message.En, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_ForwardedHeaderFromLoopback_DoesNotWarn()
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Loopback, new() { ["http:trustedProxies:0"] = null });
        await PingAsync(factory);

        Assert.DoesNotContain(await WarningsAsync(factory), warning => warning.Code == "http.forwarded_headers_unconfigured");
    }

    [Theory]
    [InlineData("http:trustedProxies:0", "10.0.0.0/24")]
    [InlineData("http:trustedProxies:0", "10.0.0.9")]
    public async Task Health_ForwardedHeaderFromTrustedProxy_DoesNotWarn(string key, string value)
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Parse("10.0.0.9"), new() { [key] = value });
        await PingAsync(factory);

        Assert.DoesNotContain(await WarningsAsync(factory), warning => warning.Code == "http.forwarded_headers_unconfigured");
    }

    [Theory]
    [InlineData("http:trustedProxies:0", "10.0.0.0/8", null)]
    [InlineData("auth:providers:0:serverDomain", "marshal.example.com", "http:trustedProxies:0")]
    public async Task Health_UntrustedPeerWithProxiesOrDomain_StillWarnsNamingThePeer(string key, string value, string? clear)
    {
        var extra = new Dictionary<string, string?> { [key] = value };
        if (clear is not null)
            extra[clear] = null;
        using MarshalApiFactory factory = LocalFactory(IPAddress.Parse("192.168.5.5"), extra);
        await PingAsync(factory);

        HealthWarning warning = Assert.Single(await WarningsAsync(factory), warning => warning.Code == "http.forwarded_headers_unconfigured");
        Assert.Contains("192.168.5.5", warning.Message.En, StringComparison.Ordinal);
        Assert.Contains("192.168.5.5", warning.Message.De, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_TrustOff_DoesNotWarnDespiteHeaders()
    {
        using MarshalApiFactory factory = LocalFactory(IPAddress.Parse("192.168.5.5"), new() { ["http:trustForwardedHeaders"] = "false", ["http:trustedProxies:0"] = null });
        await PingAsync(factory);

        Assert.DoesNotContain(await WarningsAsync(factory), warning => warning.Code == "http.forwarded_headers_unconfigured");
    }

    [Fact]
    public void Observer_LogsEachNewPeerOnce_NamingPeerAndSettingButNoHeaderValue()
    {
        var log = new CapturingLogger<ForwardedHeadersObserver>();
        var observer = new ForwardedHeadersObserver(TimeProvider.System, log);

        observer.Record(IPAddress.Parse("172.21.0.1"));
        observer.Record(IPAddress.Parse("172.21.0.1"));
        observer.Record(IPAddress.Parse("172.21.0.7"));

        Assert.Equal(2, log.Messages.Count);
        Assert.Contains("172.21.0.1", log.Messages[0], StringComparison.Ordinal);
        Assert.Contains("http.trustedProxies", log.Messages[0], StringComparison.Ordinal);
        Assert.Equal(["172.21.0.1", "172.21.0.7"], observer.Sightings.Select(sighting => sighting.Peer.ToString()));
    }

    [Fact]
    public void Observer_ManyPeers_StaysBoundedAndDoesNotFloodTheLog()
    {
        var log = new CapturingLogger<ForwardedHeadersObserver>();
        var observer = new ForwardedHeadersObserver(TimeProvider.System, log);

        for (int index = 1; index <= 200; index++)
            observer.Record(IPAddress.Parse($"203.0.113.{index}"));

        Assert.True(observer.Sightings.Count <= 8);
        Assert.True(log.Messages.Count <= 9);
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }

    private static async Task PingAsync(MarshalApiFactory factory, string header = "X-Forwarded-For", string value = "203.0.113.5", bool withForwardedHeaders = true)
    {
        HttpClient client = factory.CreateClient();
        if (withForwardedHeaders)
            client.DefaultRequestHeaders.Add(header, value);
        await client.GetAsync("/health", Ct);
    }

    /// <summary>A host with a local provider; a null value removes a setting the test factory sets by default.</summary>
    private static MarshalApiFactory LocalFactory(IPAddress remote, Dictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?> { ["auth:providers:0:name"] = "local", ["auth:providers:0:type"] = "local" };
        foreach ((string key, string? value) in extra ?? [])
        {
            if (value is not null)
                settings[key] = value;
        }

        var factory = new MarshalApiFactory(settings) { RemoteIp = remote };
        foreach (string key in (extra ?? []).Where(pair => pair.Value is null).Select(pair => pair.Key))
            factory.Settings.Remove(key);
        return factory;
    }

    private static async Task<string> LoginBodyAsync(MarshalApiFactory factory)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/auth/local/login", new { userName = "x", password = "y" }, Ct);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    private static async Task<IReadOnlyList<HealthWarning>> WarningsAsync(MarshalApiFactory factory)
    {
        _ = factory.Server;
        return await factory.Services.GetRequiredService<ISystemHealth>().GetWarningsAsync(Ct);
    }
}
