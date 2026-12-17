using Marshal.Api.Hooks;
using Marshal.Tasks.Webhooks;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Tests.Hooks;

public sealed class HookRateLimiterTests
{
    [Fact]
    public void TryAcquire_BeyondTheLimit_IsRefused()
    {
        using HookRateLimiter limiter = Create(requestsPerMinute: 2);

        Assert.True(limiter.TryAcquire("a"));
        Assert.True(limiter.TryAcquire("a"));
        Assert.False(limiter.TryAcquire("a"));
    }

    [Fact]
    public void TryAcquire_OtherToken_HasItsOwnLimit()
    {
        using HookRateLimiter limiter = Create(requestsPerMinute: 1);
        Assert.True(limiter.TryAcquire("a"));

        Assert.True(limiter.TryAcquire("b"));
        Assert.False(limiter.TryAcquire("a"));
    }

    [Fact]
    public void TryAcquire_AfterDispose_Throws()
    {
        HookRateLimiter limiter = Create(requestsPerMinute: 1);
        limiter.Dispose();

        Assert.Throws<ObjectDisposedException>(() => limiter.TryAcquire("a"));
    }

    private static HookRateLimiter Create(int requestsPerMinute) =>
        new(Options.Create(new WebhookOptions { RequestsPerMinute = requestsPerMinute }));
}
