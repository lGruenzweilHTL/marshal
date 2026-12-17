namespace Marshal.Plugins.Bundles;

/// <summary>The subscription to a source that never changes.</summary>
internal sealed class NoSubscription : IDisposable
{
    public static NoSubscription Instance { get; } = new();

    private NoSubscription()
    {
    }

    public void Dispose()
    {
    }
}
