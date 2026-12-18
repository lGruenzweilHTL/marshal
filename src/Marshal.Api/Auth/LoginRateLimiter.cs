using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Auth;

/// <summary>
/// The fixed one-minute window per client address for <c>/auth/local/*</c> (<c>auth.loginAttemptsPerMinute</c>). Owned by
/// the container and disposed with the host, like <see cref="Hooks.HookRateLimiter"/>.
/// </summary>
internal sealed class LoginRateLimiter(IOptions<AuthOptions> options) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = options.Value.LoginAttemptsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));

    /// <summary>Counts one request from <paramref name="address"/>; null when allowed, else how long until the window resets.</summary>
    public TimeSpan? TryAcquire(string address)
    {
        using RateLimitLease lease = _limiter.AttemptAcquire(address);
        if (lease.IsAcquired)
            return null;

        return lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter) ? retryAfter : TimeSpan.FromMinutes(1);
    }

    public void Dispose() => _limiter.Dispose();
}
