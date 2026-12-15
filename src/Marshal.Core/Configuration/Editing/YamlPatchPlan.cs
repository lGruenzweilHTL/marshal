namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// The text edits of one operation and what the patched text must look like. <see cref="SkipPath"/> is the node that
/// may change; everything else must stay equal. <see cref="ExpectedValue"/> is the new canonical value of that node
/// (a value edit), <see cref="ExpectedChildren"/> its new children (an edit of a collection).
/// </summary>
internal sealed record YamlPatchPlan(
    IReadOnlyList<YamlTextEdit> Edits,
    IReadOnlyList<YamlPathSegment> SkipPath,
    string? ExpectedValue,
    IReadOnlyList<string>? ExpectedChildren);
