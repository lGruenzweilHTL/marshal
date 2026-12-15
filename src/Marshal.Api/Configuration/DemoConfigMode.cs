using Marshal.Core.Configuration.Editing;
using Marshal.Demo;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Configuration;

/// <summary>Demo mode from <see cref="DemoOptions"/>; config editing is off while it is on.</summary>
internal sealed class DemoConfigMode(IOptions<DemoOptions> options) : IConfigDemoMode
{
    /// <inheritdoc />
    public bool IsDemo => options.Value.Enabled;
}
