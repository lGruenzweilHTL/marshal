using System.Threading.RateLimiting;
using Marshal.Tasks.Webhooks;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Hooks;

/// <summary>
/// The fixed one-minute window per token (<c>webhooks.requestsPerMinute</c>). Owned by the container and disposed with
/// the host: ASP.NET Core's rate limiting middleware never disposes its limiter, whose timer then keeps a stopped host
/// in memory.
/// </summary>
internal sealed class HookRateLimiter(IOptions<WebhookOptions> options) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(token =>
        RateLimitPartition.GetFixedWindowLimiter(token, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = options.Value.RequestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));

    /// <summary>Counts one request of <paramref name="token"/>; false when its window is used up.</summary>
    public bool TryAcquire(string token)
    {
        using RateLimitLease lease = _limiter.AttemptAcquire(token);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
