namespace Marshal.Abstractions.Tasks;

/// <summary>The folder a backup was written to and what it holds.</summary>
public sealed record BackupOutcome(string Folder, string Summary);
