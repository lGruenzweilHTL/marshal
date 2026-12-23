namespace Marshal.Abstractions.Setup;

/// <summary>What the operator did with a question: answered it, or went back to the one before.</summary>
/// <typeparam name="T">The type of the answer.</typeparam>
/// <param name="IsBack">True when the operator asked to go back; <see cref="Value"/> is then meaningless.</param>
/// <param name="Value">The checked answer.</param>
public readonly record struct SetupReply<T>(bool IsBack, T Value);

/// <summary>Builds <see cref="SetupReply{T}"/> values.</summary>
public static class SetupReply
{
    /// <summary>The operator answered.</summary>
    public static SetupReply<T> Answer<T>(T value) => new(false, value);

    /// <summary>The operator went back.</summary>
    public static SetupReply<T> Back<T>() => new(true, default!);
}

/// <summary>What the operator picked at a warning.</summary>
public enum SetupWarningChoice
{
    /// <summary>Accept the answer as it is.</summary>
    Continue,

    /// <summary>Test the same answer again (the answer may have been fixed outside the wizard).</summary>
    Retry,

    /// <summary>Go back to the question before the warning.</summary>
    Back,
}

/// <summary>One line of the review: what was asked and the answer as shown. Never holds a secret value.</summary>
/// <param name="Id">The step that asked it; choosing the line runs that step again.</param>
/// <param name="Label">The question.</param>
/// <param name="Value">The answer, or a marker such as <c>set</c> for a secret.</param>
public sealed record SetupReviewLine(string Id, string Label, string Value);
