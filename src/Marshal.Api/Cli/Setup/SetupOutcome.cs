namespace Marshal.Api.Cli.Setup;

/// <summary>What an install wrote, what it kept, and what the operator has to do by hand.</summary>
/// <param name="Written">The files written.</param>
/// <param name="Kept">The existing files that were left as they are.</param>
/// <param name="Notes">What the operator has to do by hand.</param>
/// <param name="Backup">The folder the replaced files were copied to, or null when none was replaced.</param>
/// <param name="Error">Why nothing was written (the backup failed), or null.</param>
internal sealed record SetupOutcome(IReadOnlyList<string> Written, IReadOnlyList<string> Kept, IReadOnlyList<string> Notes, string? Backup = null, string? Error = null);
