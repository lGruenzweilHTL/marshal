using System.Runtime.CompilerServices;
using Marshal.Api.Tests.Http;

namespace Marshal.Api.Tests.Hosting;

/// <summary>
/// A stopped host must not stay in memory: the suite starts hundreds of them in one process.
/// </summary>
public sealed class HostLifetimeTests
{
    private const int Hosts = 3;

    [Fact]
    public async Task Dispose_HostThatServedRequests_CanBeCollected()
    {
        var hosts = new List<WeakReference>();
        for (int i = 0; i < Hosts; i++)
            hosts.Add(await RunHostAsync());

        // The last host can still be referenced by work that is just finishing, so one survivor is not a leak.
        for (int attempt = 0; attempt < 50 && Alive(hosts) > 1; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.InRange(Alive(hosts), 0, 1);
    }

    private static int Alive(List<WeakReference> hosts) => hosts.Count(host => host.IsAlive);

    // Not inlined, so no local of this method keeps the factory alive in the caller.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> RunHostAsync()
    {
        await using var factory = new MarshalApiFactory();
        using HttpClient client = factory.CreateClient();
        (await client.GetAsync("/health", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        return new WeakReference(factory);
    }
}
