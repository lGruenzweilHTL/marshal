namespace Marshal.Core.Configuration.Migrations;

/// <summary>What a migration run changed: one line per change, and the files written.</summary>
public sealed record ConfigMigrationReport(IReadOnlyList<string> Changes, IReadOnlyList<string> WrittenFiles);
