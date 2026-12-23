using System.Collections;
using System.Text.Json.Nodes;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Tests.Configuration;

public sealed class MarshalYamlSchemaTests
{
    private static readonly JsonNode _schema = ((IConfigFileKind)new MarshalYamlFileKind(new ConfigSecretScanner(), new Hashtable())).Schema("marshal.yaml")!;

    [Fact]
    public void Schema_OtherPaths_HaveNone()
    {
        IConfigFileKind kind = new MarshalYamlFileKind(new ConfigSecretScanner(), new Hashtable());

        Assert.Null(kind.Schema("risk.yaml"));
    }

    [Theory]
    [InlineData("agent")]
    [InlineData("ha")]
    [InlineData("owner")]
    [InlineData("instance")]
    [InlineData("memory")]
    [InlineData("tasks")]
    [InlineData("notifications")]
    [InlineData("printers")]
    [InlineData("printerSnapshots")]
    [InlineData("models")]
    [InlineData("embedding")]
    [InlineData("web")]
    [InlineData("calendar")]
    [InlineData("configEditing")]
    public void Schema_EverySection_IsPresentAndMarkedRestartRequired(string section)
    {
        JsonObject property = _schema["properties"]![section]!.AsObject();

        Assert.Equal("restartRequired", property["x-marshal"]!.GetValue<string>());
    }

    [Fact]
    public void Schema_RootIsMarkedRestartRequired()
    {
        Assert.Equal("restartRequired", _schema["x-marshal"]!.GetValue<string>());
    }

    [Fact]
    public void Schema_NestedSections_AreReachableByTheirPath()
    {
        Assert.NotNull(_schema["properties"]!["web"]!["properties"]!["searxng"]!["properties"]!["url"]);
        Assert.NotNull(_schema["properties"]!["calendar"]!["properties"]!["caldav"]);
    }

    [Fact]
    public void Schema_OptionsAttributes_BecomeConstraints()
    {
        JsonObject steps = _schema["properties"]!["agent"]!["properties"]!["maxSteps"]!.AsObject();

        Assert.Equal(1, steps["minimum"]!.GetValue<long>());
        Assert.Equal(50, steps["maximum"]!.GetValue<long>());
    }

    [Fact]
    public void Schema_SecretNamesAndDurations_AreMarked()
    {
        Assert.Equal("secretName", _schema["properties"]!["ha"]!["properties"]!["tokenSecret"]!["x-marshal"]!.GetValue<string>());
        Assert.Equal("secretName", _schema["properties"]!["printers"]!["items"]!["properties"]!["apiKeySecret"]!["x-marshal"]!.GetValue<string>());
        Assert.Equal("duration", _schema["properties"]!["printers"]!["items"]!["properties"]!["babysitter"]!["properties"]!["interval"]!["x-marshal"]!.GetValue<string>());
    }

    [Fact]
    public void Read_ExampleFile_HasValuesAndNoRawOnlyPaths()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy", "config.example", "marshal.yaml"));
        var reader = new ConfigFormReader(new YamlTextPatcher());

        ConfigForm form = reader.Read(new MarshalYamlFileKind(new ConfigSecretScanner(), new Hashtable()), "marshal.yaml", text)!;

        Assert.Equal("ollama", form.Values!["embedding"]!["provider"]!.GetValue<string>());
        Assert.Null(form.Values["instance"]);
        Assert.Empty(form.RawOnlyPaths);
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Marshal.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
