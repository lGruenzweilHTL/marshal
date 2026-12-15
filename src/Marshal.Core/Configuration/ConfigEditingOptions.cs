using System.ComponentModel.DataAnnotations;

namespace Marshal.Core.Configuration;

/// <summary>
/// Settings of the config editor (<c>configEditing</c> in <c>marshal.yaml</c>).
/// </summary>
public sealed class ConfigEditingOptions
{
    /// <summary>History copies kept per file (or skill folder) in <c>/data/config-history</c>; older ones are deleted.</summary>
    [Range(1, 1000, ErrorMessage = "configEditing.historyLimit must be between {1} and {2}.")]
    public int HistoryLimit { get; set; } = 50;
}
