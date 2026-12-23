using Marshal.Api.Cli.Checks;
using Marshal.Api.Tests.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Cli;

public sealed class ServiceCheckSourceTests : IDisposable
{
    private readonly MarshalApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public void Services_NothingOptionalConfigured_NoServiceChecks()
    {
        _ = _factory.Server;

        IInstanceCheckSource source = _factory.Services.GetServices<IInstanceCheckSource>().Single(item => item is ServiceCheckSource);

        Assert.Empty(source.GetChecks());
    }

    [Fact]
    public void Sources_ModelsAreAlwaysRegistered()
    {
        _ = _factory.Server;

        Assert.Contains(_factory.Services.GetServices<IInstanceCheckSource>(), item => item is ModelCheckSource);
    }
}
