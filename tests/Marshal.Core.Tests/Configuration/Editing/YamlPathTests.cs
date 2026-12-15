using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Tests.Configuration.Editing;

public sealed class YamlPathTests
{
    [Fact]
    public void Parse_KeysAndIndexes_ReturnsSegments()
    {
        Result<IReadOnlyList<YamlPathSegment>> result = YamlPath.Parse("rules[2].tier");

        Assert.True(result.IsSuccess);
        Assert.Equal(["rules", "#2", "tier"], result.Value.Select(Describe));
    }

    [Fact]
    public void Parse_EscapedDot_KeepsItInTheKey()
    {
        Result<IReadOnlyList<YamlPathSegment>> result = YamlPath.Parse(@"satellites.assist_satellite\.kitchen.verbosity");

        Assert.Equal(["satellites", "assist_satellite.kitchen", "verbosity"], result.Value.Select(Describe));
    }

    [Fact]
    public void Parse_ConsecutiveIndexes_AreSegments()
    {
        Assert.Equal(["#0", "#1"], YamlPath.Parse("[0][1]").Value.Select(Describe));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".a")]
    [InlineData("a.")]
    [InlineData("a..b")]
    [InlineData("a[x]")]
    [InlineData("a[1")]
    [InlineData("a[-1]")]
    [InlineData("a[1]b")]
    public void Parse_BadPath_Fails(string path)
    {
        Result<IReadOnlyList<YamlPathSegment>> result = YamlPath.Parse(path);

        Assert.True(result.IsFailure);
        Assert.Equal(YamlPatchErrorCodes.InvalidPath, result.Error.Code);
    }

    [Fact]
    public void Format_RoundTripsParse()
    {
        const string Path = @"satellites.assist_satellite\.kitchen.denyTools[1].x[0]";

        string formatted = YamlPath.Format(YamlPath.Parse(Path).Value);

        Assert.Equal(Path, formatted);
    }

    private static string Describe(YamlPathSegment segment) => segment.IsIndex ? $"#{segment.Index}" : segment.Key!;
}
