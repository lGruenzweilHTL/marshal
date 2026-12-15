using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Tests.Configuration.Editing;

public sealed class ConfigSchemaTests
{
    public enum Mode
    {
        Off,
        LowPower,
    }

    [Fact]
    public void Of_PropertyNames_AreCamelCase()
    {
        JsonNode schema = ConfigSchema.Of(typeof(Sample));

        JsonObject properties = Properties(schema);
        Assert.True(properties.ContainsKey("maxSteps"));
        Assert.True(properties.ContainsKey("apiKeySecret"));
        Assert.False(properties.ContainsKey("MaxSteps"));
    }

    [Fact]
    public void Of_RangeAttribute_BecomesMinimumAndMaximum()
    {
        JsonObject property = Property(typeof(Sample), "maxSteps");

        Assert.Equal(1, property["minimum"]!.GetValue<long>());
        Assert.Equal(50, property["maximum"]!.GetValue<long>());
    }

    [Fact]
    public void Of_RegularExpressionAttribute_BecomesPattern()
    {
        JsonObject property = Property(typeof(Sample), "code");

        Assert.Equal("^[a-z]+$", property["pattern"]!.GetValue<string>());
    }

    [Fact]
    public void Of_Enum_BecomesCamelCaseEnumList()
    {
        JsonObject property = Property(typeof(Sample), "mode");

        Assert.Equal(["off", "lowPower"], property["enum"]!.AsArray().Select(value => value!.GetValue<string>()));
    }

    [Fact]
    public void Of_PropertyEndingInSecret_IsMarkedSecretName()
    {
        JsonObject property = Property(typeof(Sample), "apiKeySecret");

        Assert.Equal("secretName", property["x-marshal"]!.GetValue<string>());
        Assert.False(Property(typeof(Sample), "code").ContainsKey("x-marshal"));
    }

    [Fact]
    public void Of_TimeSpanProperty_IsMarkedDuration()
    {
        Assert.Equal("duration", Property(typeof(Sample), "timeout")["x-marshal"]!.GetValue<string>());
        Assert.Equal("duration", Property(typeof(Sample), "optionalTimeout")["x-marshal"]!.GetValue<string>());
    }

    [Fact]
    public void Of_NestedListAndDictionary_KeepsHints()
    {
        JsonObject properties = Properties(ConfigSchema.Of(typeof(Sample)));

        JsonObject item = properties["children"]!["items"]!.AsObject();
        Assert.Equal("secretName", item["properties"]!["tokenSecret"]!["x-marshal"]!.GetValue<string>());
        JsonObject value = properties["byName"]!["additionalProperties"]!.AsObject();
        Assert.Equal("secretName", value["properties"]!["tokenSecret"]!["x-marshal"]!.GetValue<string>());
    }

    [Fact]
    public void Compose_Sections_AreNestedAndMarkedRestartRequired()
    {
        JsonNode schema = ConfigSchema.Compose(
            [
                new ConfigSchemaSection("alpha", typeof(Child)),
                new ConfigSchemaSection("web:search", typeof(Child)),
                new ConfigSchemaSection(null, typeof(Root)),
            ],
            restartRequired: true);

        JsonObject properties = Properties(schema);
        Assert.Equal("restartRequired", properties["alpha"]!["x-marshal"]!.GetValue<string>());
        Assert.Equal("secretName", properties["alpha"]!["properties"]!["tokenSecret"]!["x-marshal"]!.GetValue<string>());
        Assert.Equal("restartRequired", properties["web"]!["x-marshal"]!.GetValue<string>());
        Assert.Equal("restartRequired", properties["web"]!["properties"]!["search"]!["x-marshal"]!.GetValue<string>());
        Assert.True(properties.ContainsKey("rootValue"));
        Assert.Equal("restartRequired", properties["rootValue"]!["x-marshal"]!.GetValue<string>());
        Assert.Equal("restartRequired", schema["x-marshal"]!.GetValue<string>());
    }

    [Fact]
    public void Compose_WithoutRestart_HasNoRestartHint()
    {
        JsonNode schema = ConfigSchema.Compose([new ConfigSchemaSection("alpha", typeof(Child))], restartRequired: false);

        Assert.False(Properties(schema)["alpha"]!.AsObject().ContainsKey("x-marshal"));
    }

    private static JsonObject Properties(JsonNode schema) => schema["properties"]!.AsObject();

    private static JsonObject Property(Type type, string name) => Properties(ConfigSchema.Of(type))[name]!.AsObject();

    public sealed class Sample
    {
        [Range(1, 50)]
        public int MaxSteps { get; set; } = 8;

        [RegularExpression("^[a-z]+$")]
        public string Code { get; set; } = "a";

        public Mode Mode { get; set; }

        public string? ApiKeySecret { get; set; }

        public TimeSpan Timeout { get; set; }

        public TimeSpan? OptionalTimeout { get; set; }

        public List<Child> Children { get; set; } = [];

        public Dictionary<string, Child> ByName { get; set; } = [];
    }

    public sealed class Child
    {
        public string? TokenSecret { get; set; }
    }

    public sealed class Root
    {
        public int RootValue { get; set; }
    }
}
