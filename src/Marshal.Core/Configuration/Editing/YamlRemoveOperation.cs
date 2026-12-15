namespace Marshal.Core.Configuration.Editing;

/// <summary>Removes the mapping entry or block sequence item at <c>Path</c> with its own lines.</summary>
/// <param name="Path">The path of the entry or item.</param>
public sealed record YamlRemoveOperation(string Path) : YamlPatchOperation(Path);
