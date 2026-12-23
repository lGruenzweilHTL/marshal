namespace Marshal.Abstractions.Setup;

/// <summary>
/// How the setup wizard asks its questions and shows what it does: interactively on a terminal, or from options and an
/// answers file.
/// </summary>
public interface ISetupPrompter
{
    /// <summary>Opens the session with a title.</summary>
    void Begin(string title);

    /// <summary>
    /// Asks a text or choice question and returns the checked answer (the default for an empty input), or "back" when the
    /// operator pressed <c>Esc</c> or typed <c>&lt;</c>.
    /// </summary>
    SetupReply<string> Ask(SetupQuestion question);

    /// <summary>
    /// Asks a question with several answers at once: tick any of the choices. The reply holds the values in the order of the
    /// choices, or "back" when the operator pressed <c>Esc</c> or typed <c>&lt;</c>.
    /// </summary>
    SetupReply<IReadOnlyList<string>> AskMany(SetupMultiQuestion question);

    /// <summary>Asks a yes or no question; <paramref name="id"/> names the answer like <see cref="SetupQuestion.Id"/>.</summary>
    SetupReply<bool> Confirm(string id, string text, bool defaultValue);

    /// <summary>
    /// Asks for a secret value, typed hidden. The value is empty when skipped (or, with <paramref name="hasCurrent"/>, when
    /// the operator keeps the value given before).
    /// </summary>
    SetupReply<string> AskSecret(string id, string text, bool required, bool hasCurrent);

    /// <summary>
    /// Shows a warning and asks what to do. <paramref name="canRetry"/> is false where testing again would change nothing.
    /// Without a person to ask the answer is always <see cref="SetupWarningChoice.Continue"/>.
    /// </summary>
    SetupWarningChoice Warn(string id, string text, bool canRetry);

    /// <summary>
    /// Shows all answers and asks which to change. The reply is the id of a line, or an empty value to write the files.
    /// "Back" returns to the last question.
    /// </summary>
    SetupReply<string> Review(IReadOnlyList<SetupReviewLine> lines);

    /// <summary>Prints an information, warning or error line.</summary>
    void Note(SetupNoteKind kind, string text);

    /// <summary>Closes the session with a summary line.</summary>
    void End(string summary);
}
