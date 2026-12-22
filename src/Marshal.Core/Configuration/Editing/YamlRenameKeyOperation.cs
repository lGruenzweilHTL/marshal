namespace Marshal.Core.Configuration.Editing;

/// <summary>Renames the key of the mapping entry at <c>Path</c> within its mapping; value, comments and position stay.</summary>
/// <param name="Path">The path of the entry.</param>
/// <param name="NewKey">The new key: letters, digits, <c>_</c> and <c>-</c>, starting with a letter or <c>_</c>.</param>
public sealed record YamlRenameKeyOperation(string Path, string NewKey) : YamlPatchOperation(Path);
