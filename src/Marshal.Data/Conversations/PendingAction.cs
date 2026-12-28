using Marshal.Abstractions.Guard;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Runs;
using Marshal.Abstractions.Sessions;
using Marshal.Abstractions.Tasks;

namespace Marshal.Data.Conversations;

/// <summary>
/// A confirm-tier call frozen server-side until a user action decides it.
/// </summary>
public sealed class PendingAction : IOwned
{
    public required PendingActionId Id { get; init; }

    public required OwnerId OwnerId { get; init; }

    public SessionId? SessionId { get; init; }

    public TaskId? TaskId { get; init; }

    /// <summary>In the approval queue (with or without a task); never confirmed by input in its session.</summary>
    public bool Queued { get; init; }

    public string? SatelliteId { get; init; }

    /// <summary>The run that asked (no foreign key: runs are purged by retention).</summary>
    public RunId? RunId { get; init; }

    /// <summary>JSON list of the run's taint sources (kind, first step).</summary>
    public string Taint { get; init; } = "[]";

    /// <summary>Internal tool id.</summary>
    public required string Tool { get; init; }

    /// <summary>The tool's definition fingerprint at the frozen call (MCP tools), otherwise null.</summary>
    public string? ToolFingerprint { get; init; }

    /// <summary>JSON list of the tool id globs frozen with the call (the tools a new task gets), otherwise null.</summary>
    public string? ToolPolicy { get; init; }

    /// <summary>Frozen arguments (JSON object).</summary>
    public required string Args { get; init; }

    public required string Summary { get; init; }

    /// <summary>JSON array of reasons: code + localized sentence.</summary>
    public required string Reasons { get; init; }

    public required string Nonce { get; init; }

    /// <summary>Language the reasons are phrased in.</summary>
    public required string Language { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    public PendingActionStatus Status { get; set; } = PendingActionStatus.Pending;

    public DecidedBy? DecidedBy { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>A queued approval of a task is decided and its task not yet resumed.</summary>
    public bool ResumePending { get; set; }
}
