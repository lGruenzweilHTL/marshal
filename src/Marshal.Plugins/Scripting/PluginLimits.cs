namespace Marshal.Plugins.Scripting;

/// <summary>
/// Limits of one plugin call. Fixed by Marshal: no manifest, setting or configuration key changes them.
/// </summary>
public sealed record PluginLimits
{
    /// <summary>The limits Marshal runs with.</summary>
    public static PluginLimits Default { get; } = new();

    /// <summary>Time of a whole call, including waiting for servers.</summary>
    public TimeSpan TotalTime { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Time of one HTTP request.</summary>
    public TimeSpan RequestTime { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Bytes the script may allocate in total.</summary>
    public long Memory { get; init; } = 64_000_000;

    /// <summary>Statements the script may execute.</summary>
    public int Statements { get; init; } = 5_000_000;

    /// <summary>Nested function calls.</summary>
    public int CallDepth { get; init; } = 200;

    /// <summary>Bytes of the native stack a script may use.</summary>
    public int StackBytes { get; init; } = 4_000_000;

    /// <summary>Time of one regular expression.</summary>
    public TimeSpan RegexTime { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Pause before a failed <c>GET</c> is sent again; doubled for the second time.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>HTTP requests of one call.</summary>
    public int Requests { get; init; } = 20;

    /// <summary>Bytes of one HTTP response.</summary>
    public int ResponseBytes { get; init; } = 5_000_000;

    /// <summary>UTF-8 bytes of a result.</summary>
    public int ResultBytes { get; init; } = 256 * 1024;

    /// <summary>Calls of all plugins running at once.</summary>
    public int ParallelCalls { get; init; } = 4;

    /// <summary>Elements of one array.</summary>
    public uint ArrayLength { get; init; } = 1_000_000;

    /// <summary>Characters of a text built by <c>join</c>, <c>replace</c> or <c>JSON.stringify</c>.</summary>
    public int TextLength { get; init; } = 16_000_000;

    /// <summary>Levels a value may be nested when it is written as JSON or text.</summary>
    public int ValueDepth { get; init; } = 64;

    /// <summary>How long the caller waits for a script that does not stop after its time is over.</summary>
    public TimeSpan StopGrace { get; init; } = TimeSpan.FromSeconds(2);
}
