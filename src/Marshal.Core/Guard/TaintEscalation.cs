using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Tools;

namespace Marshal.Core.Guard;

/// <summary>
/// Which tools a run's taint raises to confirm; the one rule for the guard and the visibility filter.
/// </summary>
internal static class TaintEscalation
{
    /// <summary>
    /// <see cref="ToolDescriptor.Persists"/> tools for any taint; <see cref="ToolDescriptor.Acts"/> tools for any
    /// taint other than the event that started the run, so event automations keep switching.
    /// </summary>
    public static bool Applies(ToolDescriptor tool, TaintState taint) =>
        (tool.Persists && taint.IsTainted) || (tool.Acts && taint.Sources.Any(source => source.Kind != TaintSource.EventKind));
}
