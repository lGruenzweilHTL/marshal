namespace Marshal.Api.Cli.Setup;

/// <summary>How a test of an answer ended.</summary>
internal enum ProbeStatus
{
    /// <summary>Everything that could be checked is right.</summary>
    Ok,

    /// <summary>Something is wrong; <see cref="ProbeResult.Message"/> says what to do. Never blocks the setup.</summary>
    Warning,

    /// <summary>The target does not exist yet (the Ollama container of this install): nothing is said.</summary>
    NotTestable,
}

/// <summary>What a probe found. The message is fixed text; nothing a server answered and no secret is ever in it.</summary>
/// <param name="Status">How the test ended.</param>
/// <param name="Message">For a warning: what is wrong and what to do.</param>
/// <param name="TimeZone">Home Assistant's time zone, when it was read.</param>
internal sealed record ProbeResult(ProbeStatus Status, string Message = "", string? TimeZone = null)
{
    /// <summary>The models a server lists (empty when it lists none or the probe does not list).</summary>
    public IReadOnlyList<string> Models { get; init; } = [];
}
