namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// One part of a composed schema (<see cref="ConfigSchema.Compose"/>): the options class bound at <paramref name="Path"/>
/// (<c>:</c> separated, camelCase), or merged into the root when the path is <c>null</c>.
/// </summary>
/// <param name="Path">Configuration section path (<c>web:searxng</c>); null merges the type's properties into the root.</param>
/// <param name="Type">The bound type.</param>
public sealed record ConfigSchemaSection(string? Path, Type Type);
