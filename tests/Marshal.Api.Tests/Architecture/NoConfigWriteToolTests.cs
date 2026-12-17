using System.Reflection;
using Marshal.Abstractions.Plugins;
using Marshal.Abstractions.Tools;
using Marshal.Api.Tests.Auth;
using Marshal.Api.Tests.Http;
using Marshal.Core.Configuration.Editing;
using Marshal.Plugins.Catalog;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Architecture;

/// <summary>
/// The config editor is for people: no tool offered to the model may write under <c>/config</c>. Checked on every
/// registered tool source (built-in and dynamic): no tool id names config editing, and no tool depends on the editor,
/// the store, the plugin catalog or the history. The same holds for plugins: no tool can approve, change or configure one.
/// </summary>
public sealed class NoConfigWriteToolTests
{
    private static readonly Type[] Forbidden = [typeof(IConfigEditor), typeof(IConfigFileStore), typeof(IConfigHistory), typeof(IPluginCatalog), typeof(IPluginApprovals)];

    [Fact]
    public async Task NoRegisteredTool_WritesConfig()
    {
        await using var factory = new MarshalApiFactory(AuthFactory.Local().ToSettings(0));
        IServiceProvider services = factory.Services;
        IEnumerable<IToolSource> sources = [.. services.GetServices<IToolSource>(), .. services.GetServices<IToolSourceProvider>().SelectMany(provider => provider.Sources)];
        List<ITool> tools = [];
        foreach (IToolSource source in sources)
            tools.AddRange(await source.GetToolsAsync(TestContext.Current.CancellationToken));

        Assert.NotEmpty(tools);
        Assert.DoesNotContain(tools, tool => tool.Descriptor.Id.ToString().Contains("config", StringComparison.OrdinalIgnoreCase));
        foreach (ITool tool in tools)
        {
            IEnumerable<Type> dependencies = tool.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Select(field => field.FieldType)
                .Concat(tool.GetType().GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SelectMany(constructor => constructor.GetParameters().Select(parameter => parameter.ParameterType)));
            Assert.DoesNotContain(dependencies, type => Forbidden.Contains(type));
        }
    }
}
