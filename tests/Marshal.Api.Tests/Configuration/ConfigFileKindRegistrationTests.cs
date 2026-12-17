using Marshal.Api.Tests.Http;
using Marshal.Core.Configuration.Editing;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Configuration;

public sealed class ConfigFileKindRegistrationTests
{
    [Fact]
    public void Host_RegistersTheSevenFileKinds_AndTasksMatchNone()
    {
        using var factory = new MarshalApiFactory();
        _ = factory.CreateClient();

        IConfigFileKind[] kinds = [.. factory.Services.GetServices<IConfigFileKind>()];

        Assert.Equal(["marshal", "mcp", "plugins", "risk", "satellites", "skill", "template"], kinds.Select(kind => kind.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(kinds, kind => kind.Matches("tasks/briefing.yaml"));
        Assert.DoesNotContain(kinds, kind => kind.Matches("plugins/sunshade/plugin.yaml"));
        Assert.Equal("marshal", Assert.Single(kinds, kind => kind.Matches("marshal.yaml")).Name);
        Assert.Equal(["marshal"], kinds.Where(kind => kind.RequiresRestart).Select(kind => kind.Name));
    }

    [Fact]
    public void Host_RegistersTheEditorAndValueSources()
    {
        using var factory = new MarshalApiFactory();
        _ = factory.CreateClient();

        Assert.IsType<ConfigEditor>(factory.Services.GetRequiredService<IConfigEditor>());
        Assert.IsType<Marshal.Api.Configuration.ConfigurationRootValueSources>(factory.Services.GetRequiredService<IConfigValueSources>());
    }
}
