namespace Marshal.Core.Configuration.Editing;

/// <summary>Adds an item at the end of the sequence at <c>Path</c> (created when missing).</summary>
/// <param name="Path">The path of the sequence.</param>
/// <param name="Value">The new item.</param>
public sealed record YamlAppendOperation(string Path, object? Value) : YamlPatchOperation(Path);
