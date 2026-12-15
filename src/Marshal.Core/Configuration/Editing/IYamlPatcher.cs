using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// Applies edits to YAML text and keeps everything else (comments, blank lines, quoting, key order) as it was.
/// Pure: text in, text out.
/// </summary>
public interface IYamlPatcher
{
    /// <summary>
    /// Applies <paramref name="operations"/> in order. An empty list returns <paramref name="text"/> unchanged.
    /// Fails with <see cref="YamlPatchErrorCodes.RawOnly"/> when an operation touches an anchor, alias, tag or merge key,
    /// and with another <c>config.*</c> code for a bad path or value. The result is parsed again and checked.
    /// </summary>
    Result<string> Apply(string text, IReadOnlyList<YamlPatchOperation> operations);

    /// <summary>
    /// The paths the patcher refuses to edit (anchors, aliases, tags, merge keys, entries it cannot address). A path is
    /// raw-only when it equals or lies below one of the returned paths. The format is that of <see cref="YamlPath"/>.
    /// </summary>
    Result<IReadOnlyList<string>> FindRawOnlyPaths(string text);
}
