using System.Text.Json;
using System.Text.RegularExpressions;
using Marshal.Abstractions;
using Marshal.Core.Configuration;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Http;
using Marshal.Plugins.Tests.Scripting;

namespace Marshal.Plugins.Tests;

/// <summary>The plugin template authors copy, and the type definition next to it.</summary>
public sealed partial class TemplateTests
{
    private static readonly string _templates = Path.Combine(RepositoryRoot(), "templates", "plugins");

    [Fact]
    public void Template_IsValid()
    {
        var runner = new ScriptRunner();
        var scanner = new ConfigSecretScanner();

        var plugin = CheckedPlugin.Of(PluginBundleReader.ReadDirectory(Path.Combine(_templates, "example"), isBundled: false, scanner), new HashSet<string>(), runner.Host, scanner);

        Assert.Empty(plugin.Problems);
        Assert.Equal("example", plugin.Manifest!.Id);
        Assert.Equal("example-weather", Assert.Single(plugin.Skills).Name);
    }

    [Fact]
    public async Task Template_ToolWorksWithAnAnswerOfTheService()
    {
        var runner = new ScriptRunner { Settings = { ["latitude"] = JsonSerializer.SerializeToElement(48.21), ["longitude"] = JsonSerializer.SerializeToElement(16.37) } };
        runner.Http.Answer = (_, _) => Task.FromResult<Result<PluginHttpResponse>>(
            new PluginHttpResponse(200, "application/json", """{"current":{"temperature_2m":7.4,"wind_speed_10m":12.1}}"""u8.ToArray()));
        string script = File.ReadAllText(Path.Combine(_templates, "example", "plugin.js")).Replace("function current(", "function run(", StringComparison.Ordinal);

        Result<string> result = await runner.RunSourceAsync(script);

        Assert.Equal("""{"temperature":7.4,"windSpeed":12.1}""", result.Value);
        PluginHttpRequest request = Assert.Single(runner.Http.Requests);
        Assert.Equal(("weather", "forecast"), (request.Connection, request.Path));
    }

    [Fact]
    public async Task TypeDefinition_ListsExactlyWhatTheSandboxProvides()
    {
        string types = File.ReadAllText(Path.Combine(_templates, "marshal.d.ts"));

        Result<string> provided = await new ScriptRunner().RunAsync("""
            const refused = call => { try { call(); } catch (error) { return error.message.match(/Allowed are: (.*)\./)[1].split(', ').sort(); } };
            return {
              Marshal: Object.keys(marshal).sort(),
              MarshalHttp: Object.keys(marshal.http).sort(),
              MarshalResponse: Object.keys(marshal.http.get('api', '')).sort(),
              MarshalGetOptions: refused(() => marshal.http.get('api', '', { wrong: 1 })),
              MarshalRequestOptions: refused(() => marshal.http.request('api', { wrong: 1 })),
            };
            """);

        foreach (JsonProperty part in JsonDocument.Parse(provided.Value).RootElement.EnumerateObject())
            Assert.Equal(part.Value.EnumerateArray().Select(name => name.GetString()), Members(types, part.Name));
    }

    private static IEnumerable<string> Members(string types, string name)
    {
        string body = Regex.Match(types, $@"interface {name} \{{(.*?)\n\}}", RegexOptions.Singleline).Groups[1].Value;
        return MemberPattern().Matches(body).Select(match => match.Groups[1].Value).Order(StringComparer.Ordinal);
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Marshal.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Marshal.sln not found.");
    }

    [GeneratedRegex(@"^  (?:readonly )?(\w+)\??[(:]", RegexOptions.Multiline)]
    private static partial Regex MemberPattern();
}
