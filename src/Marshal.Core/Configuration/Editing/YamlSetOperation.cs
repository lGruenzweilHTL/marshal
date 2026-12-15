namespace Marshal.Core.Configuration.Editing;

/// <summary>Replaces the value at <c>Path</c>; missing mappings on the way (and the last key) are created.</summary>
/// <param name="Path">The path of the value.</param>
/// <param name="Value">The new value.</param>
public sealed record YamlSetOperation(string Path, object? Value) : YamlPatchOperation(Path);
