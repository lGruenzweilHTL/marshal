namespace Marshal.Abstractions.Setup;

/// <summary>
/// How the setup wizard asks its questions and shows what it does: interactively on a terminal, or from options and an
/// answers file.
/// </summary>
public interface ISetupPrompter
{
    /// <summary>Opens the session with a title.</summary>
    void Begin(string title);

    /// <summary>Asks a text or choice question and returns the checked answer (the default for an empty input).</summary>
    string Ask(SetupQuestion question);

    /// <summary>Asks a yes or no question; <paramref name="id"/> names the answer like <see cref="SetupQuestion.Id"/>.</summary>
    bool Confirm(string id, string text, bool defaultValue);

    /// <summary>Asks for a secret value, typed hidden. Returns an empty string when skipped.</summary>
    string AskSecret(string id, string text, bool required);

    /// <summary>Prints an information, warning or error line.</summary>
    void Note(SetupNoteKind kind, string text);

    /// <summary>Closes the session with a summary line.</summary>
    void End(string summary);
}
