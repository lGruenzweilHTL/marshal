namespace Marshal.Core.Configuration.Editing;

/// <summary>Adds the entry <c>Key</c> at the end of the mapping at <c>Path</c> (created when missing). The key must not exist.</summary>
/// <param name="Path">The path of the mapping.</param>
/// <param name="Key">The new key (a single key, not a path).</param>
/// <param name="Value">The new value.</param>
public sealed record YamlAddOperation(string Path, string Key, object? Value) : YamlPatchOperation(Path);
