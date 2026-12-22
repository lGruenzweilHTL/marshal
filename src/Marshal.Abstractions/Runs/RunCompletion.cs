using Marshal.Abstractions.Execution;

namespace Marshal.Abstractions.Runs;

/// <summary>
/// How a run ended.
/// </summary>
/// <param name="Outcome">Outcome.</param>
/// <param name="Reason">Why (e.g. <c>latency_cap</c>, <c>step_limit</c>), if not a normal end.</param>
/// <param name="TaintSources">Taint sources of the run (empty when untainted).</param>
public sealed record RunCompletion(RunOutcome Outcome, string? Reason, IReadOnlyList<TaintSource> TaintSources)
{
    /// <summary>
    /// The reason of a run whose last reply ended at the model's output limit (outcome <c>ok</c>): the reply is
    /// incomplete, and clients mark it as cut off.
    /// </summary>
    public const string OutputLimitReason = "output_limit";

    /// <summary>Milliseconds from the request to the first <c>delta</c> event; null when the run sent none.</summary>
    public int? TimeToFirstDeltaMs { get; init; }
}
