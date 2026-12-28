using System.Text.Json;
using Marshal.Abstractions.Guard;

namespace Marshal.Abstractions.Tools;

/// <summary>
/// What the registry, the guard and the recorder need to know about a tool.
/// </summary>
public sealed record ToolDescriptor
{
    /// <summary>Internal id.</summary>
    public required ToolId Id { get; init; }

    /// <summary>Description shown to the model.</summary>
    public required string Description { get; init; }

    /// <summary>JSON schema of the arguments object.</summary>
    public required JsonElement ParametersSchema { get; init; }

    /// <summary>Tier used when no risk rule matches.</summary>
    public RiskTier DefaultTier { get; init; } = RiskTier.Safe;

    /// <summary>Output is third-party content; it taints the run and is wrapped as untrusted data.</summary>
    public bool UntrustedOutput { get; init; }

    /// <summary>Taint source kind recorded when <see cref="UntrustedOutput"/> is set (defaults to the namespace).</summary>
    public string? TaintKind { get; init; }

    /// <summary>Persists state the agent acts on later; escalated to confirm in tainted runs.</summary>
    public bool Persists { get; init; }

    /// <summary>
    /// Changes something in the physical world (switches, plays, moves); escalated to confirm in runs that read
    /// untrusted content other than the event that started them.
    /// </summary>
    public bool Acts { get; init; }

    /// <summary>Results are recorded as references only, never as content.</summary>
    public bool Sensitive { get; init; }

    /// <summary>
    /// Arguments that make a call at least confirm tier when they are set (not missing and not null), with the
    /// reason to show (e.g. <c>overrideQuietHoursUntil</c> → <see cref="ConfirmationReasonCode.QuietHoursOverride"/>).
    /// </summary>
    public IReadOnlyDictionary<string, ConfirmationReasonCode> ConfirmingArguments { get; init; } = new Dictionary<string, ConfirmationReasonCode>();

    /// <summary>
    /// Short line per language (<c>de</c>, <c>en</c>) spoken in a voice turn before this tool runs when it is
    /// usually slow (e.g. "Let me look at the printer."). Built-in tools and tools of plugins only.
    /// </summary>
    public IReadOnlyDictionary<string, string> Fillers { get; init; } = new Dictionary<string, string>();

    /// <summary>Built-in chat widget shown after a successful call in a web turn (e.g. <c>printer</c>); null = none.</summary>
    public string? Widget { get; init; }
}
