using System.Text.Json.Nodes;

namespace Marshal.Core.Configuration.Editing;

/// <summary>What the form view needs for one file: the schema, the parsed values and the paths the form cannot edit.</summary>
/// <param name="Schema">JSON Schema of the file (of the frontmatter for Markdown files).</param>
/// <param name="Values">The parsed values; <c>null</c> when the text is not valid YAML (the form is unusable then).</param>
/// <param name="RawOnlyPaths">Paths (<see cref="YamlPath"/> format) that can only be edited as text.</param>
public sealed record ConfigForm(JsonNode Schema, JsonNode? Values, IReadOnlyList<string> RawOnlyPaths);
