using System.Collections;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Tests.Configuration;

public sealed class ConfigurationRootValueSourcesTests : IDisposable
{
    private const string Yaml = """
        http:
          pathBase: /marshal
          trustForwardedHeaders: true
        instance:
          timeZone: Europe/Vienna
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("marshal-sources-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string MainFile => Path.Combine(_directory, "marshal.yaml");

    private ConfigurationRootValueSources Create(Hashtable? environment = null) => new(_directory, environment ?? []);

    [Fact]
    public async Task Source_KeyNotSetAnywhere_IsDefault()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);

        ConfigValueSource source = Create().Source("http:urls");

        Assert.Equal(ConfigValueOrigin.Default, source.Origin);
        Assert.Null(source.Variable);
    }

    [Fact]
    public async Task Source_KeyInFile_IsFile()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);

        Assert.Equal(ConfigValueOrigin.File, Create().Source("http:pathBase").Origin);
        Assert.Equal(ConfigValueOrigin.File, Create().Source("HTTP:PathBase").Origin);
    }

    [Fact]
    public async Task Source_Variable_WinsOverFileAndNamesTheVariableExactly()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);
        var environment = new Hashtable { ["MARSHAL__Http__PathBase"] = "/other", ["MARSHAL__Owner__Language"] = "de", ["MARSHAL_SECRET_X"] = "s" };

        ConfigurationRootValueSources sources = Create(environment);

        ConfigValueSource overridden = sources.Source("http:pathBase");
        Assert.Equal(ConfigValueOrigin.Variable, overridden.Origin);
        Assert.Equal("MARSHAL__Http__PathBase", overridden.Variable);
        ConfigValueSource onlyVariable = sources.Source("owner:language");
        Assert.Equal(ConfigValueOrigin.Variable, onlyVariable.Origin);
        Assert.Equal("MARSHAL__Owner__Language", onlyVariable.Variable);
        Assert.Equal(ConfigValueOrigin.File, sources.Source("http:trustForwardedHeaders").Origin);
    }

    [Fact]
    public async Task Sources_ListsFileAndVariableKeysSorted_NotSecretVariables()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);
        var environment = new Hashtable { ["MARSHAL__Http__PathBase"] = "/other", ["MARSHAL_SECRET_X"] = "s", ["PATH"] = "/bin" };

        IReadOnlyList<ConfigValueSource> sources = Create(environment).Sources();

        Assert.Equal(["http:pathBase", "http:trustForwardedHeaders", "instance:timeZone"], sources.Select(source => source.Key));
        Assert.Equal(ConfigValueOrigin.Variable, sources[0].Origin);
    }

    [Fact]
    public async Task Source_NoFile_IsDefault()
    {
        Assert.Equal(ConfigValueOrigin.Default, Create().Source("http:pathBase").Origin);
        Assert.Empty(Create().Sources());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task RestartPending_UnchangedFile_IsEmpty()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);

        Assert.Empty(Create().RestartPending());
    }

    [Fact]
    public async Task RestartPending_ChangedAddedAndRemovedKeys_AreListedSorted()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);
        ConfigurationRootValueSources sources = Create();

        await File.WriteAllTextAsync(MainFile, "http:\n  pathBase: /changed\n  trustForwardedHeaders: true\nowner:\n  language: de\n", Cancel);

        Assert.Equal(["http:pathBase", "instance:timeZone", "owner:language"], sources.RestartPending());
    }

    [Fact]
    public async Task RestartPending_ChangeThenRevert_IsEmptyAgain()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);
        ConfigurationRootValueSources sources = Create();
        await File.WriteAllTextAsync(MainFile, Yaml.Replace("/marshal", "/x", StringComparison.Ordinal), Cancel);
        Assert.Single(sources.RestartPending());

        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);

        Assert.Empty(sources.RestartPending());
    }

    [Fact]
    public async Task RestartPending_CommentOnlyChange_IsNotPending()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);
        ConfigurationRootValueSources sources = Create();

        await File.WriteAllTextAsync(MainFile, "# note\n" + Yaml, Cancel);

        Assert.Empty(sources.RestartPending());
    }

    [Fact]
    public async Task RestartPending_FileCreatedAfterStart_ListsItsKeys()
    {
        ConfigurationRootValueSources sources = Create();

        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);

        Assert.Equal(3, sources.RestartPending().Count);
    }

    [Fact]
    public async Task RestartPending_FileBrokenByOutsideEdit_DoesNotThrow()
    {
        await File.WriteAllTextAsync(MainFile, Yaml, Cancel);
        ConfigurationRootValueSources sources = Create();

        await File.WriteAllTextAsync(MainFile, "http: [unclosed\n", Cancel);

        Assert.Empty(sources.RestartPending());
    }
}
