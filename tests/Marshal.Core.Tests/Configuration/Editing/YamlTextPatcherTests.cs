using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Core.Tests.Configuration.Editing;

public sealed class YamlTextPatcherTests
{
    private readonly YamlTextPatcher _patcher = new();

    // ---- set ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Set_PlainScalar_KeepsCommentsBeforeBesideAndAfter()
    {
        const string Text = "# head\na: old   # beside\n# between\nb: 1\n# tail\n";

        string result = Apply(Text, new YamlSetOperation("a", "new"));

        Assert.Equal("# head\na: new   # beside\n# between\nb: 1\n# tail\n", result);
    }

    [Fact]
    public void Set_QuotedScalar_KeepsQuotesAndComments()
    {
        const string Text = "# head\na: \"old\" # beside\nb: 'x'\n# tail\n";

        string result = Apply(Text, new YamlSetOperation("a", "new"), new YamlSetOperation("b", "y"));

        Assert.Equal("# head\na: \"new\" # beside\nb: 'y'\n# tail\n", result);
    }

    [Fact]
    public void Set_BlockScalar_KeepsHeaderCommentAndComments()
    {
        const string Text = "# before\nnote: |  # hdr\n  line one\n  line two\n\n# after\nother: 1\n";

        string result = Apply(Text, new YamlSetOperation("note", "x\ny\nz\n"));

        Assert.Equal("# before\nnote: |  # hdr\n  x\n  y\n  z\n\n# after\nother: 1\n", result);
    }

    [Fact]
    public void Set_BlockScalarToSingleLine_BecomesInlineAndKeepsHeaderComment()
    {
        const string Text = "# before\nnote: |  # hdr\n  line one\n  line two\n# after\nother: 1\n";

        string result = Apply(Text, new YamlSetOperation("note", "short"));

        Assert.Equal("# before\nnote: short  # hdr\n# after\nother: 1\n", result);
    }

    [Fact]
    public void Set_ScalarToMultilineString_BecomesLiteralBlock()
    {
        string result = Apply("a:\n  b: old # c\n  c: 1\n", new YamlSetOperation("a.b", "one\ntwo"));

        Assert.Equal("a:\n  b: |- # c\n    one\n    two\n  c: 1\n", result);
    }

    [Fact]
    public void Set_NestedAndIndexedPaths_ChangeOnlyThatValue()
    {
        const string Text = "rules:\n  - tool: a\n    tier: safe\n  - tool: b\n    tier: safe # keep\n  - tool: c\n    tier: safe\n";

        string result = Apply(Text, new YamlSetOperation("rules[2].tier", "confirm"), new YamlSetOperation("rules[1].tool", "bb"));

        Assert.Equal("rules:\n  - tool: a\n    tier: safe\n  - tool: bb\n    tier: safe # keep\n  - tool: c\n    tier: confirm\n", result);
    }

    [Fact]
    public void Set_SequenceItem_ReplacesTheItem()
    {
        string result = Apply("list:\n  - a  # one\n  - b\n", new YamlSetOperation("list[0]", "z"));

        Assert.Equal("list:\n  - z  # one\n  - b\n", result);
    }

    [Fact]
    public void Set_ValueTypes_AreWrittenAsTheirYamlType()
    {
        const string Text = "a: x\nb: x\nc: x\nd: x\ne: x\nf: x\ng: x\nh: x\n";

        string result = Apply(
            Text,
            new YamlSetOperation("a", true),
            new YamlSetOperation("b", 42),
            new YamlSetOperation("c", 1.5),
            new YamlSetOperation("d", null),
            new YamlSetOperation("e", "true"),
            new YamlSetOperation("f", "12"),
            new YamlSetOperation("g", "a: b # c"),
            new YamlSetOperation("h", string.Empty));

        string[] lines = result.Split('\n');
        Assert.Equal("a: true", lines[0]);
        Assert.Equal("b: 42", lines[1]);
        Assert.Equal("c: 1.5", lines[2]);
        Assert.Equal("d: null", lines[3]);
        Assert.Matches("""^e: ['"]true['"]$""", lines[4]);
        Assert.Matches("""^f: ['"]12['"]$""", lines[5]);
        Assert.Matches("""^g: ['"]a: b # c['"]$""", lines[6]);
        Assert.Matches("""^h: ['"]{2}$""", lines[7]);
    }

    [Fact]
    public void Set_CollectionValues_AreWrittenAsBlocks()
    {
        const string Text = "a: x\nb:\n  c: x\nd: y\n";

        string result = Apply(
            Text,
            new YamlSetOperation("a", new[] { "p", "q" }),
            new YamlSetOperation("b.c", new Dictionary<string, object?> { ["k"] = 1, ["l"] = "m" }));

        Assert.Equal("a:\n  - p\n  - q\nb:\n  c:\n    k: 1\n    l: m\nd: y\n", result);
    }

    [Fact]
    public void Set_BlockCollectionToScalar_ReplacesTheWholeCollection()
    {
        string result = Apply("a:\n  b: 1\n  c: 2\nd: 3\n", new YamlSetOperation("a", "x"));

        Assert.Equal("a: x\nd: 3\n", result);
    }

    [Fact]
    public void Set_EmptyValue_FillsIt()
    {
        string result = Apply("a:   # c\nb: 1\n", new YamlSetOperation("a", "x"));

        Assert.Equal("a: x   # c\nb: 1\n", result);
    }

    [Fact]
    public void Set_InsideFlowMapping_ReplacesOnlyTheValue()
    {
        const string Text = "- match: { tool: \"ha.*\", domain: [lock, cover] }\n  tier: confirm\n";

        string result = Apply(Text, new YamlSetOperation("[0].match.tool", "ha.light"), new YamlSetOperation("[0].match.domain[1]", "alarm"));

        Assert.Equal("- match: { tool: \"ha.light\", domain: [lock, alarm] }\n  tier: confirm\n", result);
    }

    [Fact]
    public void Set_MissingPath_CreatesTheMappings()
    {
        const string Text = "a: 1\n# end\n";

        string result = Apply(Text, new YamlSetOperation("b.c.d", 5));

        Assert.Equal("a: 1\nb:\n  c:\n    d: 5\n# end\n", result);
    }

    [Fact]
    public void Set_BelowAnExistingMapping_CreatesOnlyTheMissingPart()
    {
        const string Text = "satellites:\n  kitchen:\n    verbosity: short\n";

        string result = Apply(Text, new YamlSetOperation("satellites.kitchen.notes", "Cooking"), new YamlSetOperation("satellites.hall.verbosity", "long"));

        Assert.Equal("satellites:\n  kitchen:\n    verbosity: short\n    notes: Cooking\n  hall:\n    verbosity: long\n", result);
    }

    [Fact]
    public void Set_BelowAnEmptyKey_FillsTheKey()
    {
        string result = Apply("a:\nb: 1\n", new YamlSetOperation("a.x", 2));

        Assert.Equal("a:\n  x: 2\nb: 1\n", result);
    }

    [Fact]
    public void Set_KeyWithDotsThroughEscape_FindsTheKey()
    {
        const string Text = "satellites:\n  assist_satellite.kitchen:\n    verbosity: short\n";

        string result = Apply(Text, new YamlSetOperation(@"satellites.assist_satellite\.kitchen.verbosity", "long"));

        Assert.Equal("satellites:\n  assist_satellite.kitchen:\n    verbosity: long\n", result);
    }

    [Fact]
    public void Set_IntoAnEmptyText_CreatesTheEntry()
    {
        Assert.Equal("a: 1\n", Apply(string.Empty, new YamlSetOperation("a", 1)));
        Assert.Equal("# only a comment\na:\n  b: 1\n", Apply("# only a comment\n", new YamlSetOperation("a.b", 1)));
    }

    [Fact]
    public void Set_KeepsCrLfLineEndings()
    {
        string result = Apply("a: 1\r\nb:\r\n  c: 2\r\n", new YamlSetOperation("b.d", 3), new YamlSetOperation("a", 9));

        Assert.Equal("a: 9\r\nb:\r\n  c: 2\r\n  d: 3\r\n", result);
    }

    // ---- no-op -------------------------------------------------------------------------------------------------

    [Fact]
    public void Apply_NoOperations_ReturnsTheInputByteForByte()
    {
        const string Text = "\ufeff# odd\r\n\r\na:    [1,2 ,  3]   #c\n\tb: !!str x\n";

        Result<string> result = _patcher.Apply(Text, []);

        Assert.True(result.IsSuccess);
        Assert.Equal(Text, result.Value);
    }

    [Fact]
    public void Apply_NoOperationsOnInvalidYaml_StillReturnsTheInput()
    {
        const string Text = "a: [1, 2\n";

        Assert.Equal(Text, Apply(Text));
    }

    // ---- add ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Add_TopLevel_AppendsAfterTheLastEntry()
    {
        const string Text = "# head\na: 1\nb:\n  c: 2   # note\n# trailing comment\n";

        string result = Apply(Text, new YamlAddOperation("b", "d", 3));

        Assert.Equal("# head\na: 1\nb:\n  c: 2   # note\n  d: 3\n# trailing comment\n", result);
    }

    [Fact]
    public void Add_ToTheRootWithAnEmptyPath_AppendsAtColumnZero()
    {
        string result = Apply("a: 1\nb:\n  c: 2\n", new YamlAddOperation(string.Empty, "z", "last"));

        Assert.Equal("a: 1\nb:\n  c: 2\nz: last\n", result);
    }

    [Fact]
    public void Add_NestedMapping_UsesTheMappingsIndentation()
    {
        const string Text = "satellites:\n    kitchen:\n        verbosity: short\n        notes: n\n    hall:\n        verbosity: long\n";

        string result = Apply(Text, new YamlAddOperation("satellites.kitchen", "denyTools", new[] { "mail.*" }));

        Assert.Equal(
            "satellites:\n    kitchen:\n        verbosity: short\n        notes: n\n        denyTools:\n          - mail.*\n    hall:\n        verbosity: long\n",
            result);
    }

    [Fact]
    public void Add_ToMappingInSequenceItem_AlignsWithTheItsKeys()
    {
        string result = Apply("rules:\n  - tool: a\n    tier: safe\n  - tool: b\n", new YamlAddOperation("rules[1]", "tier", "confirm"));

        Assert.Equal("rules:\n  - tool: a\n    tier: safe\n  - tool: b\n    tier: confirm\n", result);
    }

    [Fact]
    public void Add_ToTheTopLevelOfAFileWithoutTrailingNewline_AddsTheNewline()
    {
        string result = Apply("a: 1\nb: 2", new YamlAddOperation(string.Empty, "c", 3));

        Assert.Equal("a: 1\nb: 2\nc: 3\n", result);
    }

    [Fact]
    public void Add_ToFlowMapping_InsertsBeforeTheClosingBrace()
    {
        string result = Apply("m: { a: 1, b: 2 }  # c\nn: {}\n", new YamlAddOperation("m", "c", 3), new YamlAddOperation("n", "x", "z"));

        Assert.Equal("m: { a: 1, b: 2, c: 3 }  # c\nn: {x: z}\n", result);
    }

    [Fact]
    public void Add_ToAnEmptyKey_CreatesTheMapping()
    {
        string result = Apply("a:\nb: 1\n", new YamlAddOperation("a", "x", 1));

        Assert.Equal("a:\n  x: 1\nb: 1\n", result);
    }

    [Fact]
    public void Add_ExistingKey_Fails()
    {
        AssertFailure("m:\n  a: 1\n", YamlPatchErrorCodes.PathExists, new YamlAddOperation("m", "a", 2));
        AssertFailure("a: 1\n", YamlPatchErrorCodes.PathExists, new YamlAddOperation(string.Empty, "a", 2));
    }

    // ---- append ------------------------------------------------------------------------------------------------

    [Fact]
    public void Append_BlockSequence_AddsAnItemWithTheItemsIndentation()
    {
        const string Text = "a:\n    - one\n    - two   # last\nb: 1\n";

        string result = Apply(Text, new YamlAppendOperation("a", "three"));

        Assert.Equal("a:\n    - one\n    - two   # last\n    - three\nb: 1\n", result);
    }

    [Fact]
    public void Append_IndentlessBlockSequence_KeepsTheStyle()
    {
        string result = Apply("a:\n- one\n- two\nb: 1\n", new YamlAppendOperation("a", "three"));

        Assert.Equal("a:\n- one\n- two\n- three\nb: 1\n", result);
    }

    [Fact]
    public void Append_MappingItem_IsWrittenAsABlockItem()
    {
        string result = Apply("rules:\n  - tool: a\n    tier: safe\n", new YamlAppendOperation("rules", new Dictionary<string, object?> { ["tool"] = "b", ["tier"] = "confirm" }));

        Assert.Equal("rules:\n  - tool: a\n    tier: safe\n  - tool: b\n    tier: confirm\n", result);
    }

    [Fact]
    public void Append_FlowSequence_InsertsBeforeTheClosingBracket()
    {
        string result = Apply("a: [x, y]   # c\nb: []\nc: [\n  p,\n  q\n]\n", new YamlAppendOperation("a", "z"), new YamlAppendOperation("b", "first"), new YamlAppendOperation("c", "r"));

        Assert.Equal("a: [x, y, z]   # c\nb: [first]\nc: [\n  p,\n  q, r\n]\n", result);
    }

    [Fact]
    public void Append_MissingOrEmptySequence_CreatesIt()
    {
        string result = Apply("a:\nb: 1\n", new YamlAppendOperation("a", "x"), new YamlAppendOperation("c.d", "w"));

        Assert.Equal("a:\n  - x\nb: 1\nc:\n  d:\n    - w\n", result);
    }

    [Fact]
    public void Append_ToAMapping_Fails()
    {
        AssertFailure("a:\n  b: 1\n", YamlPatchErrorCodes.InvalidPath, new YamlAppendOperation("a", "x"));
    }

    // ---- rename ------------------------------------------------------------------------------------------------

    [Fact]
    public void Rename_Key_KeepsValueAndComments()
    {
        const string Text = "# head\na:\n  # about old\n  old: 5   # beside\n  other: 1\n# tail\n";

        string result = Apply(Text, new YamlRenameKeyOperation("a.old", "fresh"));

        Assert.Equal("# head\na:\n  # about old\n  fresh: 5   # beside\n  other: 1\n# tail\n", result);
    }

    [Fact]
    public void Rename_KeyWithBlockValue_KeepsTheBlock()
    {
        string result = Apply("old:\n  x: 1\n  y: [1, 2]\nz: 3\n", new YamlRenameKeyOperation("old", "new"));

        Assert.Equal("new:\n  x: 1\n  y: [1, 2]\nz: 3\n", result);
    }

    [Fact]
    public void Rename_QuotedKey_ReplacesTheWholeKey()
    {
        string result = Apply("\"old\": 1\n", new YamlRenameKeyOperation("old", "new"));

        Assert.Equal("new: 1\n", result);
    }

    [Fact]
    public void Rename_MissingKey_Fails() =>
        AssertFailure("a: 1\n", YamlPatchErrorCodes.PathNotFound, new YamlRenameKeyOperation("b", "c"));

    [Fact]
    public void Rename_ToAnExistingKey_Fails() =>
        AssertFailure("a: 1\nb: 2\n", YamlPatchErrorCodes.InvalidPath, new YamlRenameKeyOperation("a", "b"));

    [Fact]
    public void Rename_ToAnUnsafeKey_Fails() =>
        AssertFailure("a: 1\n", YamlPatchErrorCodes.InvalidPath, new YamlRenameKeyOperation("a", "x: y"));

    [Fact]
    public void Rename_SequenceItem_Fails() =>
        AssertFailure("a:\n  - 1\n", YamlPatchErrorCodes.InvalidPath, new YamlRenameKeyOperation("a[0]", "b"));

    // ---- remove ------------------------------------------------------------------------------------------------

    [Fact]
    public void Remove_Entry_DeletesItsLinesAndTrailingCommentOnly()
    {
        const string Text = "# head\na: 1\n# about b\nb: 2   # trailing\nc:\n  d: 3\n  e: 4\nf: 5\n";

        string result = Apply(Text, new YamlRemoveOperation("b"), new YamlRemoveOperation("c"));

        Assert.Equal("# head\na: 1\n# about b\nf: 5\n", result);
    }

    [Fact]
    public void Remove_NestedEntry_KeepsSiblings()
    {
        string result = Apply("a:\n  b: 1\n  c: 2 # two\n  d: 3\n", new YamlRemoveOperation("a.c"));

        Assert.Equal("a:\n  b: 1\n  d: 3\n", result);
    }

    [Fact]
    public void Remove_SequenceItem_DeletesTheItemsLines()
    {
        string result = Apply("rules:\n  - tool: a\n    tier: x\n  - tool: b # bee\n  - tool: c\n", new YamlRemoveOperation("rules[0]"), new YamlRemoveOperation("rules[0]"));

        Assert.Equal("rules:\n  - tool: c\n", result);
    }

    [Fact]
    public void Remove_FirstKeyOfASequenceItem_KeepsTheRest()
    {
        string result = Apply("rules:\n  - tool: a\n    tier: x\n", new YamlRemoveOperation("rules[0].tool"));

        Assert.Equal("rules:\n  - tier: x\n", result);
    }

    [Fact]
    public void Remove_LastEntry_LeavesTheParentEmpty()
    {
        string result = Apply("a:\n  b: 1\nc: 2\n", new YamlRemoveOperation("a.b"));

        Assert.Equal("a:\nc: 2\n", result);
    }

    [Fact]
    public void Remove_FromFlowCollection_IsRawOnly()
    {
        AssertFailure("a: [x, y]\n", YamlPatchErrorCodes.RawOnly, new YamlRemoveOperation("a[0]"));
    }

    [Fact]
    public void Remove_MissingPath_Fails()
    {
        AssertFailure("a: 1\n", YamlPatchErrorCodes.PathNotFound, new YamlRemoveOperation("b"));
        AssertFailure("a: [1]\n", YamlPatchErrorCodes.PathNotFound, new YamlRemoveOperation("a[3]"));
    }

    // ---- raw only ----------------------------------------------------------------------------------------------

    [Fact]
    public void Set_OnAnAnchoredValue_IsRawOnly()
    {
        const string Text = "base: &b\n  x: 1\nother: *b\nplain: 2\n";

        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("base", "v"));
        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("base.x", 2));
        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlAddOperation("base", "y", 2));
        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlRemoveOperation("base"));
    }

    [Fact]
    public void Set_OnAnAlias_IsRawOnly()
    {
        const string Text = "base: &b\n  x: 1\nother: *b\nplain: 2\n";

        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("other", "v"));
        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("other.x", 2));
    }

    [Fact]
    public void Set_OnATaggedValue_IsRawOnly()
    {
        const string Text = "t: !!str 5\nu:\n  v: !custom x\n";

        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("t", "6"));
        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("u.v", "y"));
        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlRemoveOperation("u.v"));
    }

    [Fact]
    public void Set_ReplacingAMappingThatContainsAnAnchor_IsRawOnly()
    {
        AssertFailure("a:\n  b: &x 1\nc: *x\n", YamlPatchErrorCodes.RawOnly, new YamlSetOperation("a", "gone"));
    }

    [Fact]
    public void Set_BelowAMergeKey_IsRawOnly()
    {
        const string Text = "base: &b\n  x: 1\nm:\n  <<: *b\n  y: 2\n";

        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("m.<<", "v"));
        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("m.x", 3));
        AssertFailure(Text, YamlPatchErrorCodes.RawOnly, new YamlSetOperation("m.z", 3));
    }

    [Fact]
    public void Set_NextToAnchorsAndAliases_StillWorks()
    {
        const string Text = "base: &b\n  x: 1\nother: *b\nplain: 2\n";

        Assert.Equal("base: &b\n  x: 1\nother: *b\nplain: 3\n", Apply(Text, new YamlSetOperation("plain", 3)));
    }

    [Fact]
    public void FindRawOnlyPaths_ReportsAnchorsAliasesTagsAndMergeKeys()
    {
        const string Text = "base: &b\n  x: 1\nother: *b\nt: !!str 5\nm:\n  <<: *b\n  y: 2\nlist:\n  - &i 1\n  - *i\n  - plain\nok: 1\n";

        Result<IReadOnlyList<string>> result = _patcher.FindRawOnlyPaths(Text);

        Assert.True(result.IsSuccess);
        Assert.Equal(["base", "other", "t", @"m.<<", "list[0]", "list[1]"], result.Value);
    }

    [Fact]
    public void FindRawOnlyPaths_PlainFile_IsEmpty()
    {
        Result<IReadOnlyList<string>> result = _patcher.FindRawOnlyPaths("a: 1\nb: [x, {y: 2}]\nc: |\n  text\n");

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
    }

    // ---- errors ------------------------------------------------------------------------------------------------

    [Fact]
    public void Apply_InvalidYaml_FailsWithTheCode()
    {
        AssertFailure("a: [1, 2\n", YamlPatchErrorCodes.InvalidYaml, new YamlSetOperation("a", 1));
    }

    [Fact]
    public void Apply_MultipleDocuments_IsRawOnly()
    {
        AssertFailure("a: 1\n---\nb: 2\n", YamlPatchErrorCodes.RawOnly, new YamlSetOperation("a", 2));
    }

    [Fact]
    public void Set_BadPaths_Fail()
    {
        AssertFailure("a: 1\n", YamlPatchErrorCodes.InvalidPath, new YamlSetOperation("a..b", 1));
        AssertFailure("a: 1\n", YamlPatchErrorCodes.InvalidPath, new YamlSetOperation("a.b", 1));
        AssertFailure("a: [1]\n", YamlPatchErrorCodes.InvalidPath, new YamlSetOperation("a.b", 1));
        AssertFailure("a:\n  b: 1\n", YamlPatchErrorCodes.InvalidPath, new YamlSetOperation("a[0]", 1));
        AssertFailure("a: [1]\n", YamlPatchErrorCodes.PathNotFound, new YamlSetOperation("a[4]", 1));
        AssertFailure("a: 1\n", YamlPatchErrorCodes.PathNotFound, new YamlSetOperation("b[0].c", 1));
    }

    [Fact]
    public void Set_UnsupportedValue_Fails()
    {
        AssertFailure("a: 1\n", YamlPatchErrorCodes.InvalidValue, new YamlSetOperation("a", new object()));
        AssertFailure("a: 1\n", YamlPatchErrorCodes.InvalidValue, new YamlSetOperation("a", double.NaN));
    }

    [Fact]
    public void Apply_FailingOperation_ReturnsNoText()
    {
        Result<string> result = _patcher.Apply("a: 1\nb: 2\n", [new YamlSetOperation("a", 5), new YamlRemoveOperation("nope")]);

        Assert.True(result.IsFailure);
    }

    // ---- example files -----------------------------------------------------------------------------------------

    public static TheoryData<string> ExampleFiles()
    {
        var data = new TheoryData<string>();
        string directory = Path.Combine(RepositoryRoot(), "deploy", "config.example");
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (file.EndsWith(".yaml", StringComparison.Ordinal) || file.EndsWith(".md", StringComparison.Ordinal))
                data.Add(Path.GetRelativePath(directory, file));
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ExampleFiles))]
    public void ExampleFile_PatchedWithNoChanges_RoundTripsExactly(string relativePath)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy", "config.example", relativePath));
        string yaml = relativePath.EndsWith(".md", StringComparison.Ordinal)
            ? Marshal.Core.Configuration.MarkdownFrontmatter.Split(text)?.Yaml ?? string.Empty
            : text;

        Result<string> result = _patcher.Apply(yaml, []);

        Assert.True(result.IsSuccess);
        Assert.Equal(yaml, result.Value);
        Assert.True(_patcher.FindRawOnlyPaths(yaml).IsSuccess);
    }

    [Theory]
    [MemberData(nameof(ExampleFiles))]
    public void ExampleFile_AddingAnEntry_ChangesNothingElse(string relativePath)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy", "config.example", relativePath));
        string yaml = relativePath.EndsWith(".md", StringComparison.Ordinal)
            ? Marshal.Core.Configuration.MarkdownFrontmatter.Split(text)?.Yaml ?? string.Empty
            : text;
        if (string.IsNullOrWhiteSpace(yaml))
            return;

        string result = Apply(yaml, new YamlAddOperation(string.Empty, "zzMarshalTest", "added"));

        Assert.Contains("zzMarshalTest: added\n", result, StringComparison.Ordinal);
        Assert.Equal(yaml.TrimEnd('\n'), result.Replace("zzMarshalTest: added\n", string.Empty, StringComparison.Ordinal).TrimEnd('\n'));
    }

    [Theory]
    [MemberData(nameof(ExampleFiles))]
    public void ExampleFile_EverySetAndRemove_SucceedsOrIsRawOnly(string relativePath)
    {
        string text = File.ReadAllText(Path.Combine(RepositoryRoot(), "deploy", "config.example", relativePath));
        string yaml = relativePath.EndsWith(".md", StringComparison.Ordinal)
            ? Marshal.Core.Configuration.MarkdownFrontmatter.Split(text)?.Yaml ?? string.Empty
            : text;
        if (string.IsNullOrWhiteSpace(yaml))
            return;

        var stream = new YamlDotNet.RepresentationModel.YamlStream();
        stream.Load(new StringReader(yaml));
        var scalars = new List<string>();
        var all = new List<string>();
        Walk(stream.Documents[0].RootNode, [], scalars, all);
        Assert.NotEmpty(all);

        foreach (string path in scalars)
        {
            Result<string> set = _patcher.Apply(yaml, [new YamlSetOperation(path, "patched value")]);
            Assert.True(set.IsSuccess, $"set {path}: {(set.IsFailure ? set.Error.Code : null)}");
        }

        foreach (string path in all)
        {
            Result<string> remove = _patcher.Apply(yaml, [new YamlRemoveOperation(path)]);
            Assert.True(
                remove.IsSuccess || remove.Error.Code == YamlPatchErrorCodes.RawOnly,
                $"remove {path}: {(remove.IsFailure ? remove.Error.Code : null)}");
        }
    }

    private static void Walk(YamlDotNet.RepresentationModel.YamlNode node, List<YamlPathSegment> path, List<string> scalars, List<string> all)
    {
        switch (node)
        {
            case YamlDotNet.RepresentationModel.YamlMappingNode mapping:
                foreach (KeyValuePair<YamlDotNet.RepresentationModel.YamlNode, YamlDotNet.RepresentationModel.YamlNode> entry in mapping.Children)
                {
                    path.Add(YamlPathSegment.ForKey(((YamlDotNet.RepresentationModel.YamlScalarNode)entry.Key).Value!));
                    all.Add(YamlPath.Format(path));
                    Walk(entry.Value, path, scalars, all);
                    path.RemoveAt(path.Count - 1);
                }

                break;
            case YamlDotNet.RepresentationModel.YamlSequenceNode sequence:
                for (int i = 0; i < sequence.Children.Count; i++)
                {
                    path.Add(YamlPathSegment.ForIndex(i));
                    all.Add(YamlPath.Format(path));
                    Walk(sequence.Children[i], path, scalars, all);
                    path.RemoveAt(path.Count - 1);
                }

                break;
            default:
                scalars.Add(YamlPath.Format(path));
                break;
        }
    }

    // ---- helpers -----------------------------------------------------------------------------------------------

    private string Apply(string text, params YamlPatchOperation[] operations)
    {
        Result<string> result = _patcher.Apply(text, operations);
        Assert.True(result.IsSuccess, result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null);
        return result.Value;
    }

    private void AssertFailure(string text, string code, params YamlPatchOperation[] operations)
    {
        Result<string> result = _patcher.Apply(text, operations);

        Assert.True(result.IsFailure, "expected a failure");
        Assert.Equal(code, result.Error.Code);
    }

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Marshal.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
