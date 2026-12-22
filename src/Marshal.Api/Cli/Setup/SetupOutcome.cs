namespace Marshal.Api.Cli.Setup;

/// <summary>What an install wrote, what it kept, and what the operator has to do by hand.</summary>
internal sealed record SetupOutcome(IReadOnlyList<string> Written, IReadOnlyList<string> Kept, IReadOnlyList<string> Notes);
