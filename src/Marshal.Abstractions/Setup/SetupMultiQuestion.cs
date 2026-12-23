namespace Marshal.Abstractions.Setup;

/// <summary>A question whose answer is any number of its choices (none, one or several).</summary>
/// <param name="Id">Stable name of the answer; the key in an answers file (a comma separated list there).</param>
/// <param name="Text">The question.</param>
public sealed record SetupMultiQuestion(string Id, string Text)
{
    /// <summary>The entries; the answer is a list of their values.</summary>
    public IReadOnlyList<SetupChoice> Choices { get; init; } = [];

    /// <summary>The values that are ticked at first (also the answer for an empty input and for a missing answer).</summary>
    public IReadOnlyList<string> Selected { get; init; } = [];

    /// <summary>A short hint shown after the question.</summary>
    public string? Hint { get; init; }
}
