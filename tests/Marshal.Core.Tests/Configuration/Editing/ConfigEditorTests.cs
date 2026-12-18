using Marshal.Abstractions;
using Marshal.Abstractions.Audit;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;

namespace Marshal.Core.Tests.Configuration.Editing;

public sealed class ConfigEditorTests
{
    private static readonly ConfigActor Admin = new(AuditActorKind.User, "owner");
    private readonly FakeConfigFileStore _store = new();
    private readonly FakeConfigHistory _history;
    private readonly FakeConfigFileKind _kind = new();
    private readonly FakeAuditLog _audit = new();
    private readonly FakeDemoMode _demo = new();
    private readonly ConfigEditor _editor;

    private ConfigEditor EditorWithSkillKind() => new(_store, _history, [new FakeConfigFileKind("skill")], new YamlTextPatcher(), _audit, _demo, new ConfigSecretScanner());

    public ConfigEditorTests()
    {
        _history = new FakeConfigHistory(_store);
        _editor = new ConfigEditor(_store, _history, [_kind], new YamlTextPatcher(), _audit, _demo, new ConfigSecretScanner());
    }

    private CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Save_InDemoMode_RefusedBeforeEverythingElse()
    {
        _demo.IsDemo = true;
        _store.Writable = false;
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "a.yaml", "x: 2\n", "stale", Cancel);

        Assert.Equal("config.demo", outcome.Error?.Code);
        Assert.Equal("x: 1\n", _store.Files["a.yaml"]);
    }

    [Fact]
    public async Task Save_ReadOnlyDirectory_RefusedBeforeConflict()
    {
        _store.Writable = false;
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "a.yaml", "x: 2\n", "stale", Cancel);

        Assert.Equal("config.read_only", outcome.Error?.Code);
    }

    [Fact]
    public async Task Save_StaleVersion_Conflict_NothingWrittenNoHistory()
    {
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "a.yaml", "x: 2\n", "stale", Cancel);

        Assert.Equal("config.conflict", outcome.Error?.Code);
        Assert.Equal("x: 1\n", _store.Files["a.yaml"]);
        Assert.Empty(_history.Copied);
        Assert.Empty(_audit.Entries);
    }

    [Fact]
    public async Task Save_PathNoKindMatches_NotEditable()
    {
        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "tasks/briefing.json", "x", ConfigFileVersion.Absent, Cancel);

        Assert.Equal("config.not_editable", outcome.Error?.Code);
        Assert.Equal(ErrorType.NotFound, outcome.Error?.Type);
    }

    [Fact]
    public async Task Save_UnsafePath_InvalidPath()
    {
        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "skills/../x.yaml", "x", ConfigFileVersion.Absent, Cancel);

        Assert.Equal(ConfigFileErrors.InvalidPath, outcome.Error?.Code);
    }

    [Fact]
    public async Task Save_ValidationErrors_WritesNothingAndKeepsNoHistory()
    {
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "a.yaml", "BAD\n", _store.VersionOf("a.yaml"), Cancel);

        Assert.Equal("config.invalid", outcome.Error?.Code);
        Assert.Equal(2, outcome.Errors.Count);
        Assert.Equal("a.b", outcome.Errors[0].Path);
        Assert.Equal("x: 1\n", _store.Files["a.yaml"]);
        Assert.Empty(_history.Copied);
        Assert.Empty(_kind.Reloaded);
        Assert.Empty(_audit.Entries);
    }

    [Theory]
    [InlineData("x: 1\npassword: hunter2-literal\n")]
    [InlineData("x: [1\npassword: hunter2-literal\n")]
    public async Task Save_RemovesLiteralSecret_AuditWithholdsTheDiff(string before)
    {
        _store.Files["a.yaml"] = before;

        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "a.yaml", "x: 2\n", _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.IsSuccess);
        Dictionary<string, object?> details = Assert.IsType<Dictionary<string, object?>>(Assert.Single(_audit.Entries).Details);
        Assert.DoesNotContain(details.Values, value => value?.ToString()?.Contains("hunter2", StringComparison.Ordinal) == true);
        Assert.Equal(true, details["diffWithheld"]);
    }

    [Fact]
    public async Task Delete_FileWithLiteralSecret_AuditWithholdsTheDiff()
    {
        _store.Files["a.yaml"] = "password: hunter2-literal\n";

        ConfigEditOutcome outcome = await _editor.DeleteAsync(Admin, "a.yaml", _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.IsSuccess);
        Dictionary<string, object?> details = Assert.IsType<Dictionary<string, object?>>(Assert.Single(_audit.Entries).Details);
        Assert.DoesNotContain(details.Values, value => value?.ToString()?.Contains("hunter2", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Save_Valid_CopiesHistoryWritesReloadsAndAudits()
    {
        _store.Files["a.yaml"] = "x: 1\ny: 2\n";

        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "a.yaml", "x: 1\ny: 3\n", _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(_store.VersionOf("a.yaml"), outcome.Version);
        Assert.Null(outcome.ReloadError);
        Assert.False(outcome.RestartRequired);
        Assert.Equal("x: 1\ny: 3\n", _store.Files["a.yaml"]);
        Assert.Equal(["a.yaml"], _history.Copied);
        Assert.Equal(["a.yaml"], _kind.Reloaded);
        AuditEntry entry = Assert.Single(_audit.Entries);
        Assert.Equal("config.save", entry.Action);
        Assert.Equal("a.yaml", entry.Target);
        Assert.Equal(AuditActorKind.User, entry.ActorKind);
        Dictionary<string, object?> details = Assert.IsType<Dictionary<string, object?>>(entry.Details);
        Assert.Equal("- y: 2\n+ y: 3\n", details["diff"]);
        Assert.Equal(1, details["added"]);
        Assert.Equal(1, details["removed"]);
    }

    [Fact]
    public async Task Save_ReloadFails_StillSavedAndReportsReloadError()
    {
        _store.Files["a.yaml"] = "x: 1\n";
        _kind.ReloadResult = new Error("config.invalid", "reload said no", ErrorType.Validation);

        ConfigEditOutcome outcome = await _editor.SaveAsync(Admin, "a.yaml", "x: 2\n", _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("reload said no", outcome.ReloadError);
        Assert.Equal("x: 2\n", _store.Files["a.yaml"]);
    }

    [Fact]
    public async Task Save_RestartOnlyKind_ReportsRestartRequired()
    {
        var restartKind = new FakeConfigFileKind("restart", requiresRestart: true);
        var editor = new ConfigEditor(_store, _history, [restartKind], new YamlTextPatcher(), _audit, _demo, new ConfigSecretScanner());
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await editor.SaveAsync(Admin, "a.yaml", "x: 2\n", _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.RestartRequired);
    }

    [Fact]
    public async Task Patch_ChangesOnlyTheValueAndKeepsComments()
    {
        _store.Files["a.yaml"] = "# top\nx: 1 # one\ny: 2\n";

        ConfigEditOutcome outcome = await _editor.PatchAsync(Admin, "a.yaml", [new YamlSetOperation("y", 5)], _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("# top\nx: 1 # one\ny: 5\n", _store.Files["a.yaml"]);
    }

    [Fact]
    public async Task Patch_RawOnlyPath_FailsWithPatcherCode()
    {
        _store.Files["a.yaml"] = "x: &anchor 1\n";

        ConfigEditOutcome outcome = await _editor.PatchAsync(Admin, "a.yaml", [new YamlSetOperation("x", 2)], _store.VersionOf("a.yaml"), Cancel);

        Assert.Equal("config.raw_only", outcome.Error?.Code);
        Assert.Equal("x: &anchor 1\n", _store.Files["a.yaml"]);
    }

    [Fact]
    public async Task Patch_MissingFile_NotFound()
    {
        ConfigEditOutcome outcome = await _editor.PatchAsync(Admin, "a.yaml", [new YamlSetOperation("y", 5)], ConfigFileVersion.Absent, Cancel);

        Assert.Equal(ConfigFileErrors.NotFound, outcome.Error?.Code);
    }

    [Fact]
    public async Task Patch_MarkdownFrontmatter_ChangesFrontmatterOnly()
    {
        ConfigEditor editor = EditorWithSkillKind();
        _store.Files["skills/house/SKILL.md"] = "---\nname: house\ndescription: old\n---\nBody: text\n";

        ConfigEditOutcome outcome = await editor.PatchAsync(Admin, "skills/house/SKILL.md", [new YamlSetOperation("description", "new")], _store.VersionOf("skills/house/SKILL.md"), Cancel);

        Assert.True(outcome.IsSuccess, outcome.Error?.Message);
        Assert.Equal("---\nname: house\ndescription: new\n---\nBody: text\n", _store.Files["skills/house/SKILL.md"]);
    }

    [Fact]
    public async Task Patch_CrlfSkill_SaysCrlf()
    {
        ConfigEditor editor = EditorWithSkillKind();
        _store.Files["skills/house/SKILL.md"] = "---\r\nname: house\r\n---\r\nBody\r\n";

        ConfigEditOutcome outcome = await editor.PatchAsync(Admin, "skills/house/SKILL.md", [new YamlSetOperation("description", "new")], _store.VersionOf("skills/house/SKILL.md"), Cancel);

        Assert.Equal("config.raw_only", outcome.Error?.Code);
        Assert.Contains("CRLF", outcome.Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Patch_SkillWithoutFrontmatter_SaysNoFrontmatter()
    {
        ConfigEditor editor = EditorWithSkillKind();
        _store.Files["skills/house/SKILL.md"] = "Body only\n";

        ConfigEditOutcome outcome = await editor.PatchAsync(Admin, "skills/house/SKILL.md", [new YamlSetOperation("description", "new")], _store.VersionOf("skills/house/SKILL.md"), Cancel);

        Assert.Equal("config.raw_only", outcome.Error?.Code);
        Assert.Contains("frontmatter", outcome.Error?.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_AuditFails_ReturnsSavedWithWarning()
    {
        var editor = new ConfigEditor(_store, _history, [_kind], new YamlTextPatcher(), new ThrowingAuditLog(), _demo, new ConfigSecretScanner());
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await editor.SaveAsync(Admin, "a.yaml", "x: 2\n", _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("x: 2\n", _store.Files["a.yaml"]);
        Assert.Contains("audit", outcome.ReloadError, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ThrowingAuditLog : IAuditLog
    {
        public Task RecordAsync(AuditEntry entry, CancellationToken cancellationToken) => throw new InvalidOperationException("db locked");
    }

    [Fact]
    public async Task Patch_NonMarkdownSkillFile_RawOnly()
    {
        ConfigEditor editor = EditorWithSkillKind();
        _store.Files["skills/house/notes.txt"] = "x";

        ConfigEditOutcome outcome = await editor.PatchAsync(Admin, "skills/house/notes.txt", [new YamlSetOperation("y", 1)], _store.VersionOf("skills/house/notes.txt"), Cancel);

        Assert.Equal("config.raw_only", outcome.Error?.Code);
    }

    [Fact]
    public async Task Validate_Raw_ReturnsErrorsAndWritesNothing()
    {
        _store.Files["a.yaml"] = "x: 1\n";

        Result<IReadOnlyList<ConfigValidationError>> result = await _editor.ValidateAsync("a.yaml", "BAD", Cancel);

        Assert.Equal(2, result.Value.Count);
        Assert.Equal("x: 1\n", _store.Files["a.yaml"]);
        Assert.Empty(_history.Copied);
        Assert.Empty(_kind.Reloaded);
    }

    [Fact]
    public async Task Validate_WorksInDemoModeAndReadOnly()
    {
        _demo.IsDemo = true;
        _store.Writable = false;

        Result<IReadOnlyList<ConfigValidationError>> result = await _editor.ValidateAsync("a.yaml", "x: 1\n", Cancel);

        Assert.Empty(result.Value);
    }

    [Fact]
    public async Task Validate_NewFileWithBadName_ReportsName()
    {
        Result<IReadOnlyList<ConfigValidationError>> result = await _editor.ValidateAsync("Bad.yaml", "x: 1\n", Cancel);

        Assert.Equal("The name must be lowercase.", Assert.Single(result.Value).Message);
    }

    [Fact]
    public async Task ValidatePatch_ReturnsErrorsOfPatchedText()
    {
        _store.Files["a.yaml"] = "x: 1\n";

        Result<IReadOnlyList<ConfigValidationError>> result = await _editor.ValidatePatchAsync("a.yaml", [new YamlSetOperation("x", "BAD")], Cancel);

        Assert.Equal(2, result.Value.Count);
        Assert.Equal("x: 1\n", _store.Files["a.yaml"]);
    }

    [Fact]
    public async Task Create_ChecksNamingRules()
    {
        ConfigEditOutcome outcome = await _editor.CreateAsync(Admin, "Bad.yaml", "x: 1\n", Cancel);

        Assert.Equal("config.invalid", outcome.Error?.Code);
        Assert.Equal("The name must be lowercase.", Assert.Single(outcome.Errors).Message);
        Assert.Empty(_store.Files);
    }

    [Fact]
    public async Task Create_WritesWithoutHistoryAndAudits()
    {
        ConfigEditOutcome outcome = await _editor.CreateAsync(Admin, "new.yaml", "x: 1\n", Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("x: 1\n", _store.Files["new.yaml"]);
        Assert.Empty(_history.Copied);
        Assert.Equal("config.create", Assert.Single(_audit.Entries).Action);
    }

    [Fact]
    public async Task Create_ExistingFile_Conflict()
    {
        _store.Files["new.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.CreateAsync(Admin, "new.yaml", "x: 2\n", Cancel);

        Assert.Equal("config.conflict", outcome.Error?.Code);
        Assert.Equal("x: 1\n", _store.Files["new.yaml"]);
    }

    [Fact]
    public async Task Create_InvalidContent_Refused()
    {
        ConfigEditOutcome outcome = await _editor.CreateAsync(Admin, "new.yaml", "BAD", Cancel);

        Assert.Equal("config.invalid", outcome.Error?.Code);
        Assert.Empty(_store.Files);
    }

    [Fact]
    public async Task Delete_NeedsCurrentVersion()
    {
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.DeleteAsync(Admin, "a.yaml", "stale", Cancel);

        Assert.Equal("config.conflict", outcome.Error?.Code);
        Assert.True(_store.Files.ContainsKey("a.yaml"));
        Assert.Empty(_history.Copied);
    }

    [Fact]
    public async Task Delete_KeepsHistoryCopyReloadsAndAudits()
    {
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.DeleteAsync(Admin, "a.yaml", _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.False(_store.Files.ContainsKey("a.yaml"));
        Assert.Equal(["a.yaml"], _history.Copied);
        Assert.Equal(["a.yaml"], _kind.Reloaded);
        Assert.Equal("config.delete", Assert.Single(_audit.Entries).Action);
    }

    [Fact]
    public async Task Delete_InDemoMode_Refused()
    {
        _demo.IsDemo = true;
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.DeleteAsync(Admin, "a.yaml", _store.VersionOf("a.yaml"), Cancel);

        Assert.Equal("config.demo", outcome.Error?.Code);
    }

    [Fact]
    public async Task Delete_SkillMarkdown_DeletesFolderWithFolderHistory()
    {
        ConfigEditor editor = EditorWithSkillKind();
        _store.Files["skills/house/SKILL.md"] = "x";
        _store.Files["skills/house/extra.txt"] = "y";

        ConfigEditOutcome outcome = await editor.DeleteAsync(Admin, "skills/house/SKILL.md", _store.VersionOf("skills/house/SKILL.md"), Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(["skills/house"], _history.Copied);
        Assert.Contains("delete skills/house/SKILL.md (folder)", _store.Log);
    }

    [Fact]
    public async Task History_ListAndRead_ForFileAndSkillFolder()
    {
        ConfigEditor editor = EditorWithSkillKind();
        _store.Files["a.yaml"] = "x: 1\n";
        await editor.SaveAsync(Admin, "a.yaml", "x: 2\n", _store.VersionOf("a.yaml"), Cancel);
        _store.Files["skills/house/SKILL.md"] = "one";
        await editor.SaveAsync(Admin, "skills/house/SKILL.md", "two", _store.VersionOf("skills/house/SKILL.md"), Cancel);

        ConfigHistoryEntry fileEntry = Assert.Single((await editor.ListHistoryAsync("a.yaml", Cancel)).Value);
        ConfigHistoryEntry skillEntry = Assert.Single((await editor.ListHistoryAsync("skills/house/SKILL.md", Cancel)).Value);

        Assert.Equal("x: 1\n", Assert.Single((await editor.ReadHistoryAsync("a.yaml", fileEntry.Id, Cancel)).Value.Files).Value);
        Assert.Equal("one", (await editor.ReadHistoryAsync("skills/house/SKILL.md", skillEntry.Id, Cancel)).Value.Files["SKILL.md"]);
    }

    [Fact]
    public async Task Restore_WorksLikeSaveAndIsAuditedAsRestore()
    {
        _store.Files["a.yaml"] = "x: 1\n";
        await _editor.SaveAsync(Admin, "a.yaml", "x: 2\n", _store.VersionOf("a.yaml"), Cancel);
        string id = Assert.Single((await _editor.ListHistoryAsync("a.yaml", Cancel)).Value).Id;

        ConfigEditOutcome outcome = await _editor.RestoreAsync(Admin, "a.yaml", id, _store.VersionOf("a.yaml"), Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("x: 1\n", _store.Files["a.yaml"]);
        Assert.Equal(2, _history.Copied.Count);
        AuditEntry entry = _audit.Entries[^1];
        Assert.Equal("config.restore", entry.Action);
        Assert.Contains(id, System.Text.Json.JsonSerializer.Serialize(entry.Details), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_StaleVersion_Conflict()
    {
        _store.Files["a.yaml"] = "x: 1\n";
        await _editor.SaveAsync(Admin, "a.yaml", "x: 2\n", _store.VersionOf("a.yaml"), Cancel);
        string id = Assert.Single((await _editor.ListHistoryAsync("a.yaml", Cancel)).Value).Id;

        ConfigEditOutcome outcome = await _editor.RestoreAsync(Admin, "a.yaml", id, "stale", Cancel);

        Assert.Equal("config.conflict", outcome.Error?.Code);
    }

    [Fact]
    public async Task Restore_UnknownId_NotFound()
    {
        _store.Files["a.yaml"] = "x: 1\n";

        ConfigEditOutcome outcome = await _editor.RestoreAsync(Admin, "a.yaml", "nope", _store.VersionOf("a.yaml"), Cancel);

        Assert.Equal(ConfigFileErrors.NotFound, outcome.Error?.Code);
    }

    [Fact]
    public async Task Restore_DeletedFile_RecreatesIt()
    {
        _store.Files["a.yaml"] = "x: 1\n";
        await _editor.DeleteAsync(Admin, "a.yaml", _store.VersionOf("a.yaml"), Cancel);
        string id = Assert.Single((await _editor.ListHistoryAsync("a.yaml", Cancel)).Value).Id;

        ConfigEditOutcome outcome = await _editor.RestoreAsync(Admin, "a.yaml", id, ConfigFileVersion.Absent, Cancel);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("x: 1\n", _store.Files["a.yaml"]);
    }
}
