using Marshal.Abstractions.Tools;
using Marshal.Plugins.Bundles;

namespace Marshal.Plugins.Tests.Bundles;

public sealed class PluginManifestParserTests
{
    private const string Minimal = """
        apiVersion: 1
        id: sunshade
        name: Sunshade
        version: 1.0.0
        description: Sunshades and awnings
        connections:
          api:
            auth: { type: header, name: Authorization, format: "Bearer {secret}" }
        settings:
          maxWind: { type: number, default: 40, description: Wind speed in km/h }
        tools:
          status:
            description: Position of every sunshade.
            parameters: { type: object, properties: {} }
        """;

    [Fact]
    public void Valid_ReadsEveryPart()
    {
        PluginManifest manifest = Valid("""
            apiVersion: 1
            id: sunshade
            name: Sunshade
            version: "1.0"
            description: Sunshades and awnings
            connections:
              api:
                auth: { type: header, name: Authorization, format: "Bearer {secret}" }
              weather:
                url: https://api.example/v1/
            settings:
              maxWind: { type: number, default: 40, description: Wind speed in km/h }
              zone: { type: string, description: Where the shades are }
            tools:
              status:
                description: Position of every sunshade.
                parameters: { type: object, properties: {} }
                tier: safe
                trustedOutput: true
                fillers: { de: Ich sehe nach., en: Let me check. }
              set:
                description: Moves one sunshade.
                parameters:
                  type: object
                  properties:
                    name: { type: string }
                    position: { type: integer, minimum: 0, enum: [0, 50, 100] }
                    label: { type: string, default: "5" }
                  required: [name, position]
                methods: [GET, POST]
            """);

        Assert.Equal(("sunshade", "sunshade", "Sunshade", "1.0", "Sunshades and awnings"), (manifest.Id, manifest.Namespace, manifest.Name, manifest.Version, manifest.Description));
        Assert.Equal(["api", "weather"], manifest.Connections.Select(connection => connection.Name));
        Assert.Equal((PluginAuthType.Header, "Authorization", "Bearer {secret}"), (manifest.Connections[0].Auth.Type, manifest.Connections[0].Auth.Name, manifest.Connections[0].Auth.Format));
        Assert.Null(manifest.Connections[0].Url);
        Assert.Equal((new Uri("https://api.example/v1/"), PluginAuthType.None), (manifest.Connections[1].Url, manifest.Connections[1].Auth.Type));
        Assert.Equal((PluginSettingType.Number, 40.0, false), (manifest.Settings[0].Type, manifest.Settings[0].Default!.Value.GetDouble(), manifest.Settings[0].IsRequired));
        Assert.True(manifest.Settings[1].IsRequired);
        PluginToolManifest status = manifest.Tools[0];
        Assert.Equal(("status", RiskTier.Safe, true, false), (status.Name, status.Tier, status.TrustedOutput, status.Persists));
        Assert.Equal("Ich sehe nach.", status.Fillers["de"]);
        PluginToolManifest set = manifest.Tools[1];
        Assert.Equal(["GET", "POST"], set.Methods);
        Assert.Equal("""{"type":"object","properties":{"name":{"type":"string"},"position":{"type":"integer","minimum":0,"enum":[0,50,100]},"label":{"type":"string","default":"5"}},"required":["name","position"]}""", set.Parameters.GetRawText());
    }

    [Fact]
    public void ToolDefaults_AreCautious()
    {
        PluginToolManifest tool = Assert.Single(Valid(Minimal).Tools);

        Assert.Equal((RiskTier.Confirm, false, false), (tool.Tier, tool.TrustedOutput, tool.Persists));
        Assert.Equal(["GET"], tool.Methods);
        Assert.Empty(tool.Fillers);
    }

    [Theory]
    [InlineData("methods: [POST]")]
    [InlineData("methods: [GET, DELETE]\n    persists: false")]
    public void OtherMethodThanGet_AlwaysPersists(string lines)
    {
        Assert.True(Valid($"{Minimal}\n    {lines}").Tools[0].Persists);
    }

    [Fact]
    public void FolderNameDiffers_ErrorNamesFileAndKey()
    {
        PluginProblem problem = Assert.Single(PluginManifestParser.Parse(Minimal, Folder("blinds")).Problems);

        Assert.Equal(("plugin.yaml", "id", 2), (problem.File, problem.Path, problem.Line));
        Assert.Contains("'blinds'", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsupportedApiVersion_NamesTheSupportedOnes()
    {
        PluginProblem problem = Problem(Minimal.Replace("apiVersion: 1", "apiVersion: 7", StringComparison.Ordinal));

        Assert.Equal(("apiVersion", 1), (problem.Path, problem.Line));
        Assert.Contains("supported: 1", problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("author: me", "author")]
    [InlineData("namespace: infra", "namespace")]
    public void UnknownKey_Rejected(string line, string path)
    {
        Assert.Equal(path, Problem($"{line}\n{Minimal}").Path);
    }

    [Theory]
    [InlineData("    secretName: x", "tools.status.secretName")]
    [InlineData("    tier: forbidden", "tools.status.tier")]
    [InlineData("    tier: SAFE", "tools.status.tier")]
    [InlineData("    trustedOutput: yes please", "tools.status.trustedOutput")]
    [InlineData("    methods: [TRACE]", "tools.status.methods[0]")]
    [InlineData("    methods: []", "tools.status.methods")]
    [InlineData("    fillers: { fr: Attends. }", "tools.status.fillers.fr")]
    [InlineData("  Bad-Name: { description: x, parameters: { type: object } }", "tools.Bad-Name")]
    [InlineData("  other: { description: x }", "tools.other.parameters")]
    [InlineData("  other: { parameters: { type: object } }", "tools.other.description")]
    [InlineData("  other: { description: x, parameters: { type: array } }", "tools.other.parameters")]
    public void InvalidTool_ErrorNamesTheKey(string line, string path)
    {
        Assert.Equal(path, Problem($"{Minimal}\n{line}").Path);
    }

    [Theory]
    [InlineData("{ type: header, name: Authorization }", null)]
    [InlineData("{ type: basic }", null)]
    [InlineData("{ type: query, name: apikey }", null)]
    [InlineData("{ type: header, name: X-Key, format: \"{settings.maxWind}:{secret}\" }", null)]
    [InlineData("{ type: oauth }", "connections.api.auth.type")]
    [InlineData("{ type: header }", "connections.api.auth.name")]
    [InlineData("{ type: header, name: \"Bad Name\" }", "connections.api.auth.name")]
    [InlineData("{ type: header, name: Host }", "connections.api.auth.name")]
    [InlineData("{ type: header, name: X, format: fixed }", "connections.api.auth.format")]
    [InlineData("{ type: header, name: X, format: \"{secret}{settings.nope}\" }", "connections.api.auth.format")]
    [InlineData("{ type: header, name: X, format: \"{secret}{env.HOME}\" }", "connections.api.auth.format")]
    [InlineData("{ type: basic, name: X }", "connections.api.auth.name")]
    public void Auth_CheckedPerType(string auth, string? path)
    {
        PluginManifestResult result = PluginManifestParser.Parse(Minimal.Replace("{ type: header, name: Authorization, format: \"Bearer {secret}\" }", auth, StringComparison.Ordinal), Folder("sunshade"));

        Assert.Equal(path is null ? [] : [path], result.Problems.Select(problem => problem.Path));
    }

    [Theory]
    [InlineData("http://api.example/")]
    [InlineData("api.example")]
    [InlineData("https://user:pw@api.example/")]
    [InlineData("https://api.example/?key=1")]
    public void FixedUrl_MustBePlainHttps(string url)
    {
        PluginProblem problem = Problem(Minimal.Replace("  api:\n", $"  api:\n    url: \"{url}\"\n", StringComparison.Ordinal));

        Assert.Equal("connections.api.url", problem.Path);
    }

    [Theory]
    [InlineData("{ type: date, description: x }", "settings.maxWind.type")]
    [InlineData("{ type: number }", "settings.maxWind.description")]
    [InlineData("{ type: number, description: x, default: fast }", "settings.maxWind.default")]
    [InlineData("{ type: boolean, description: x, default: 1 }", "settings.maxWind.default")]
    public void InvalidSetting_ErrorNamesTheKey(string setting, string path)
    {
        Assert.Equal(path, Problem(Minimal.Replace("{ type: number, default: 40, description: Wind speed in km/h }", setting, StringComparison.Ordinal)).Path);
    }

    [Fact]
    public void ReservedId_Rejected()
    {
        PluginProblem problem = Assert.Single(PluginManifestParser.Parse(Minimal.Replace("id: sunshade", "id: mail", StringComparison.Ordinal), Folder("mail")).Problems);

        Assert.Equal("id", problem.Path);
        Assert.Contains("reserved", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BundledId_Rejected()
    {
        var origin = new PluginOrigin("proxmox", IsBundled: false, new HashSet<string> { "proxmox" });

        PluginProblem problem = Assert.Single(PluginManifestParser.Parse(Minimal.Replace("id: sunshade", "id: proxmox", StringComparison.Ordinal), origin).Problems);

        Assert.Equal("id", problem.Path);
        Assert.Contains("bundled", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Bundled_MayUseAReservedNamespace()
    {
        PluginManifestResult result = PluginManifestParser.Parse($"namespace: infra\n{Minimal}", new PluginOrigin("sunshade", IsBundled: true, new HashSet<string> { "sunshade" }));

        Assert.Empty(result.Problems);
        Assert.Equal("infra", result.Manifest!.Namespace);
    }

    [Fact]
    public void SeveralErrors_AllReported()
    {
        PluginManifestResult result = PluginManifestParser.Parse("apiVersion: 1\nid: sunshade\nversion: 1.0.0\nextra: 1\ntools: []", Folder("sunshade"));

        Assert.Null(result.Manifest);
        Assert.Equal(["extra", "name", "description", "tools"], result.Problems.Select(problem => problem.Path));
    }

    [Theory]
    [InlineData("a: [", 1)]
    [InlineData("- a", 1)]
    [InlineData("", null)]
    public void NotAMapping_FileError(string yaml, int? line)
    {
        PluginProblem problem = Assert.Single(PluginManifestParser.Parse(yaml, Folder("sunshade")).Problems);

        Assert.Null(problem.Path);
        if (line is not null)
            Assert.NotNull(problem.Line);
    }

    [Fact]
    public void AliasesAndDuplicateKeys_Rejected()
    {
        Assert.NotEmpty(PluginManifestParser.Parse($"{Minimal}\n    tier: safe\n    tier: confirm", Folder("sunshade")).Problems);
        Assert.NotEmpty(PluginManifestParser.Parse(Minimal.Replace("{ type: object, properties: {} }", "&a { type: object, properties: { x: *a } }", StringComparison.Ordinal), Folder("sunshade")).Problems);
    }

    [Theory]
    [InlineData("description: Sunshades and awnings", "description: \"two\\nlines\"", "description")]
    [InlineData("version: 1.0.0", "version: \"\"", "version")]
    public void InvalidText_ErrorNamesTheKey(string line, string replacement, string path)
    {
        Assert.Equal(path, Problem(Minimal.Replace(line, replacement, StringComparison.Ordinal)).Path);
    }

    [Theory]
    [InlineData("{ type: object, [a]: 1, [b]: 2 }")]
    [InlineData("{ type: object, properties: { x: { type: string }, !!str x: { type: integer } } }")]
    [InlineData("{ type: object, properties: [1, 2] }")]
    [InlineData("{ type: object, properties: { a: text } }")]
    [InlineData("{ type: object, properties: { a: { type: strnig } } }")]
    [InlineData("{ type: object, properties: { a: { type: array, items: 5 } } }")]
    [InlineData("{ type: object, properties: { a: { enum: [] } } }")]
    [InlineData("{ type: object, properties: { a: { type: string } }, required: a }")]
    [InlineData("{ type: object, properties: { a: { type: string } }, required: [b] }")]
    [InlineData("{ type: object, properties: { a: { anyOf: { type: string } } } }")]
    public void InvalidParameters_Rejected(string parameters)
    {
        PluginManifestResult result = PluginManifestParser.Parse(Minimal.Replace("{ type: object, properties: {} }", parameters, StringComparison.Ordinal), Folder("sunshade"));

        Assert.Null(result.Manifest);
        Assert.All(result.Problems, problem => Assert.StartsWith("tools.status.parameters", problem.Path, StringComparison.Ordinal));
    }

    [Fact]
    public void ParametersWithEveryKindOfSchema_Accepted()
    {
        Valid(Minimal.Replace("{ type: object, properties: {} }", "{ type: object, additionalProperties: false, properties: { type: { type: [string, 'null'], enum: [a, null] }, b: { type: array, items: { type: integer, minimum: 1 } }, c: { anyOf: [{ type: number }, { const: x }] }, d: { type: object, additionalProperties: { type: boolean } }, e: {} }, required: [type] }", StringComparison.Ordinal));
    }

    [Fact]
    public void SameKeyWrittenTwice_RejectedInsteadOfTheLastOneWinning()
    {
        Assert.Contains("twice", Problem($"{Minimal}\n    tier: confirm\n    !!str tier: safe").Message, StringComparison.Ordinal);
    }

    private static PluginOrigin Folder(string name) => new(name, IsBundled: false, new HashSet<string>());

    private static PluginManifest Valid(string yaml)
    {
        PluginManifestResult result = PluginManifestParser.Parse(yaml, Folder("sunshade"));
        Assert.Empty(result.Problems);
        return result.Manifest!;
    }

    private static PluginProblem Problem(string yaml)
    {
        PluginManifestResult result = PluginManifestParser.Parse(yaml, Folder("sunshade"));
        Assert.Null(result.Manifest);
        return Assert.Single(result.Problems);
    }
}
