namespace Marshal.Abstractions.Setup;

/// <summary>One entry of a choice question.</summary>
/// <param name="Value">The answer value.</param>
/// <param name="Label">What the operator sees.</param>
public sealed record SetupChoice(string Value, string Label);

/// <summary>
/// One question of the setup wizard. With <see cref="Choices"/> the answer is one of their values, otherwise free text.
/// </summary>
/// <param name="Id">Stable name of the answer; the key in an answers file and the option name of <c>--non-interactive</c>.</param>
/// <param name="Text">The question.</param>
public sealed record SetupQuestion(string Id, string Text)
{
    /// <summary>The answer used for an empty input (empty string: the question can be skipped).</summary>
    public string Default { get; init; } = "";

    /// <summary>True when an empty answer is not acceptable (non-interactive mode lists it as missing).</summary>
    public bool Required { get; init; }

    /// <summary>The allowed answers of a choice question.</summary>
    public IReadOnlyList<SetupChoice>? Choices { get; init; }

    /// <summary>
    /// With <see cref="Choices"/>: any other text that passes <see cref="Validate"/> is an answer too (a model name the server
    /// did not list). Interactively the choices end with an entry that asks for the text.
    /// </summary>
    public bool AllowCustom { get; init; }

    /// <summary>A short hint shown after the question.</summary>
    public string? Hint { get; init; }

    /// <summary>Returns an error message for an invalid answer, otherwise null. Not called for an empty answer.</summary>
    public Func<string, string?>? Validate { get; init; }
}
