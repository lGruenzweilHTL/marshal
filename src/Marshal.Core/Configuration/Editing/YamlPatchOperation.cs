namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// One edit of a YAML text. Paths are written as <see cref="YamlPath"/> (<c>satellites.kitchen.verbosity</c>,
/// <c>rules[2].tier</c>). Values are null, strings, booleans, numbers, <see cref="System.Text.Json.JsonElement"/>,
/// sequences of values or string-keyed dictionaries of values.
/// </summary>
/// <param name="Path">The path the operation addresses.</param>
public abstract record YamlPatchOperation(string Path);
