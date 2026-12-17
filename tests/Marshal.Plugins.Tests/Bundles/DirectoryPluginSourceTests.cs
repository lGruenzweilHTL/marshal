using Marshal.Core.Configuration;
using Marshal.Plugins.Bundles;

namespace Marshal.Plugins.Tests.Bundles;

public sealed class DirectoryPluginSourceTests : IDisposable
{
    private readonly TemporaryDirectory _config = new();

    public DirectoryPluginSourceTests()
    {
        _config.Write("plugins/sunshade/plugin.yaml", "id: sunshade\n");
        _config.Write("plugins/sunshade/plugin.js", "export function status() {}\n");
        _config.Write("plugins/sunshade/skills/shade-advice/SKILL.md", "# Advice\n");
    }

    public void Dispose() => _config.Dispose();

    [Fact]
    public void Read_FilesByRelativePath()
    {
        PluginBundle bundle = Single();

        Assert.Equal(("sunshade", false), (bundle.Folder, bundle.IsBundled));
        Assert.Empty(bundle.Problems);
        Assert.Equal(["plugin.js", "plugin.yaml", "skills/shade-advice/SKILL.md"], bundle.Files.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("id: sunshade\n", bundle.Files["plugin.yaml"]);
    }

    [Fact]
    public void NoPluginsDirectory_Empty()
    {
        using var empty = new TemporaryDirectory();

        Assert.Empty(new DirectoryPluginSource(Path.Combine(empty.Path, "plugins"), new ConfigSecretScanner()).Read());
    }

    [Fact]
    public void Fingerprint_StableForTheSameContent()
    {
        string first = Single().Fingerprint!;
        _config.Write("plugins/sunshade/plugin.js", "export function status() {}\n");

        Assert.Equal(64, first.Length);
        Assert.Equal(first, Single().Fingerprint);
    }

    [Theory]
    [InlineData("plugin.js", "export function status() { }\n")]
    [InlineData("skills/shade-advice/SKILL.md", "# advice\n")]
    [InlineData("README.md", "")]
    public void Fingerprint_ChangesWithAnyByteOrFile(string file, string text)
    {
        string before = Single().Fingerprint!;

        _config.Write($"plugins/sunshade/{file}", text);

        Assert.NotEqual(before, Single().Fingerprint);
    }

    [Fact]
    public void Fingerprint_ChangesWithAPath()
    {
        _config.Write("plugins/sunshade/a.txt", "bc");
        string before = Single().Fingerprint!;

        File.Delete(Path.Combine(_config.Path, "plugins/sunshade/a.txt"));
        _config.Write("plugins/sunshade/ab.txt", "c");

        Assert.NotEqual(before, Single().Fingerprint);
    }

    [Fact]
    public void FileTooLarge_Rejected()
    {
        _config.Write("plugins/sunshade/big.txt", new string('x', (256 * 1024) + 1));

        PluginProblem problem = Problem();

        Assert.Equal("big.txt", problem.File);
        Assert.Contains("256 KB", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TooManyFiles_Rejected()
    {
        for (int i = 0; i < 62; i++)
            _config.Write($"plugins/sunshade/docs/{i}.txt", "a b");

        Assert.Contains("64 files", Problem().Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TooLargeInTotal_Rejected()
    {
        for (int i = 0; i < 5; i++)
            _config.Write($"plugins/sunshade/{i}.txt", new string('x', 250 * 1024));

        Assert.Contains("1 MB", Problem().Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(new byte[] { 0x7F, 0x45, 0x4C, 0x46, 0xFF, 0xFE })]
    [InlineData(new byte[] { 0x61, 0x00, 0x62 })]
    public void BinaryFile_RejectedByName(byte[] bytes)
    {
        _config.Write("plugins/sunshade/native.so", bytes);

        PluginProblem problem = Problem();

        Assert.Equal("native.so", problem.File);
        Assert.Contains("UTF-8 text", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TextDirectionControl_RejectedWithLine()
    {
        _config.Write("plugins/sunshade/plugin.js", "// a\nconst a = '‮';\n");

        PluginProblem problem = Problem();

        Assert.Equal(("plugin.js", 2), (problem.File, problem.Line));
    }

    [Theory]
    [InlineData("// a\n// b \r evil();\n")]
    [InlineData("// a\n// b \u2028 evil();\n")]
    [InlineData("// a\n// b \u2029 evil();\n")]
    [InlineData("// a\n// b \u0085 evil();\n")]
    [InlineData("// a\nconst b = '\u001b[2K';\n")]
    public void InvisibleLineBreakOrControlCharacter_RejectedWithLine(string script)
    {
        _config.Write("plugins/sunshade/plugin.js", script);

        PluginProblem problem = Problem();

        Assert.Equal(("plugin.js", 2), (problem.File, problem.Line));
    }

    [Fact]
    public void WindowsLineBreaksAndTabs_Accepted()
    {
        _config.Write("plugins/sunshade/plugin.js", "// a\r\n\tconst b = 1;\r\n");

        Assert.Empty(Assert.Single(Source().Read()).Problems);
    }

    [Fact]
    public void SymbolicLinkToFile_RejectedAndNotRead()
    {
        _config.Write("secret.txt", "outside");
        File.CreateSymbolicLink(Path.Combine(_config.Path, "plugins/sunshade/link.txt"), Path.Combine(_config.Path, "secret.txt"));

        PluginBundle bundle = Single();

        Assert.Equal("link.txt", Assert.Single(bundle.Problems).File);
        Assert.DoesNotContain(bundle.Files.Values, text => text.Contains("outside", StringComparison.Ordinal));
        Assert.Null(bundle.Fingerprint);
    }

    [Fact]
    public void SymbolicLinkToDirectory_Rejected()
    {
        _config.Write("other/file.txt", "outside");
        Directory.CreateSymbolicLink(Path.Combine(_config.Path, "plugins/sunshade/linked"), Path.Combine(_config.Path, "other"));

        PluginBundle bundle = Single();

        Assert.Equal("linked", Assert.Single(bundle.Problems).File);
        Assert.DoesNotContain("linked/file.txt", bundle.Files.Keys);
    }

    [Fact]
    public void PluginFolderIsALink_Rejected()
    {
        _config.Write("other/plugin.yaml", "id: linked\n");
        Directory.CreateSymbolicLink(Path.Combine(_config.Path, "plugins/linked"), Path.Combine(_config.Path, "other"));

        PluginBundle bundle = Source().Read().Single(bundle => bundle.Folder == "linked");

        Assert.Empty(bundle.Files);
        Assert.Single(bundle.Problems);
    }

    [Fact]
    public void DeeplyNestedYaml_DoesNotEndTheProcess()
    {
        _config.Write("plugins/sunshade/plugin.yaml", new string('[', 200_000));

        Assert.NotEmpty(PluginManifestParser.Parse(Single().Files["plugin.yaml"], new PluginOrigin("sunshade", false, new HashSet<string>())).Problems);
    }

    [Fact]
    public void CredentialInScript_RejectedWithLineAndWithoutValue()
    {
        _config.Write("plugins/sunshade/plugin.js", "// first\nconst key = \"sk-ant-abcdef0123\";\n");

        PluginProblem problem = Problem();

        Assert.Equal(("plugin.js", 2), (problem.File, problem.Line));
        Assert.DoesNotContain("abcdef0123", problem.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void CredentialKeyInManifest_RejectedWithKey()
    {
        _config.Write("plugins/sunshade/plugin.yaml", "id: sunshade\napiKey: hello\n");

        PluginProblem problem = Problem();

        Assert.Equal(("plugin.yaml", "apiKey", 2), (problem.File, problem.Path, problem.Line));
    }

    private DirectoryPluginSource Source() => new(Path.Combine(_config.Path, "plugins"), new ConfigSecretScanner());

    private PluginBundle Single() => Assert.Single(Source().Read());

    private PluginProblem Problem() => Assert.Single(Single().Problems);
}
