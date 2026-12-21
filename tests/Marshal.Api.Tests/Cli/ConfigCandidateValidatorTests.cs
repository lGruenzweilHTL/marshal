using Marshal.Abstractions.Setup;
using Marshal.Api.Cli;
using Marshal.Api.Cli.Setup;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli;

[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
public sealed class ConfigCandidateValidatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("marshal-candidate-").FullName;
    private readonly Dictionary<string, string> _files = [];

    public ConfigCandidateValidatorTests()
    {
        Marshal.Abstractions.Result<IReadOnlyList<SetupFile>> rendered = new SetupRenderer(new YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example"))
            .Render(new SetupWizard(new ScriptedSetupPrompter()).Run(), "1.2.3", null);
        var writer = new FileSetupWriter(_root, null, ImageUser.Fallback, (_, _, _) => true);
        foreach (SetupFile file in rendered.Value)
        {
            writer.Write(file, overwrite: true);
            if (file.Path.StartsWith("config/", StringComparison.Ordinal))
                _files[file.Path["config/".Length..]] = file.Content;
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Validate_RenderedSetup_HasNoProblems()
    {
        Assert.Empty(new ConfigCandidateValidator(Path.Combine(_root, "secrets")).Validate(_files));
    }

    [Fact]
    public void Validate_InvalidValue_NamesTheKey()
    {
        _files["marshal.yaml"] = _files["marshal.yaml"].Replace("maxSteps: 8", "maxSteps: 0", StringComparison.Ordinal);

        IReadOnlyList<ConfigValidationError> problems = new ConfigCandidateValidator(Path.Combine(_root, "secrets")).Validate(_files);

        Assert.Contains(problems, problem => problem.ToString().Contains("maxSteps", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_LeavesNoTemporaryFolderBehind()
    {
        string[] before = Directory.GetDirectories(Path.GetTempPath(), "marshal-config-check-*");

        new ConfigCandidateValidator(Path.Combine(_root, "secrets")).Validate(_files);

        Assert.Equal(before.Length, Directory.GetDirectories(Path.GetTempPath(), "marshal-config-check-*").Length);
    }
}
