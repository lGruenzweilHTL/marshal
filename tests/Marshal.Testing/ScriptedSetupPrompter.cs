using Marshal.Abstractions.Setup;

namespace Marshal.Testing;

/// <summary>
/// A prompter that answers from a script: per question id a list of inputs, used in turn. An empty input takes the default,
/// an invalid input is recorded as an error note and the next input is used, as a real prompter would ask again. The input
/// <c>&lt;</c> goes back. A warning is scripted under its id with <c>continue</c>, <c>retry</c> or <c>back</c> (unscripted:
/// continue); the review under <c>review</c> with the id of a line to change, an empty input to write the files.
/// </summary>
public sealed class ScriptedSetupPrompter : ISetupPrompter
{
    private readonly Dictionary<string, Queue<string>> _answers = new(StringComparer.Ordinal);

    /// <summary>The ids asked, in order (a repeated question after an invalid answer appears once).</summary>
    public List<string> Asked { get; } = [];

    /// <summary>The checked answers by id.</summary>
    public Dictionary<string, string> Answers { get; } = new(StringComparer.Ordinal);

    /// <summary>The questions as asked, by id.</summary>
    public Dictionary<string, SetupQuestion> Questions { get; } = new(StringComparer.Ordinal);

    /// <summary>The multiple choice questions as asked, by id.</summary>
    public Dictionary<string, SetupMultiQuestion> ManyQuestions { get; } = new(StringComparer.Ordinal);

    /// <summary>Lines printed with <see cref="Note"/>.</summary>
    public List<(SetupNoteKind Kind, string Text)> Notes { get; } = [];

    /// <summary>The warnings shown, in order, with whether "try again" was offered.</summary>
    public List<(string Id, string Text, bool CanRetry)> Warnings { get; } = [];

    /// <summary>The reviews shown, one list of lines each.</summary>
    public List<IReadOnlyList<SetupReviewLine>> Reviews { get; } = [];

    public string? Title { get; private set; }

    public string? Summary { get; private set; }

    /// <summary>Scripts the inputs for <paramref name="id"/> (<c>y</c> / <c>n</c> for confirmations).</summary>
    public ScriptedSetupPrompter Script(string id, params string[] inputs)
    {
        _answers[id] = new Queue<string>(inputs);
        return this;
    }

    public void Begin(string title) => Title = title;

    public SetupReply<string> Ask(SetupQuestion question)
    {
        Asked.Add(question.Id);
        Questions[question.Id] = question;
        while (true)
        {
            string input = Next(question.Id);
            if (input == Back)
                return SetupReply.Back<string>();
            string value = input.Length == 0 ? question.Default : input;
            if (question.Choices is { } choices && !question.AllowCustom && choices.All(choice => choice.Value != value))
                throw new InvalidOperationException($"'{value}' is not a choice of '{question.Id}'.");
            if (value.Length > 0 && question.Validate?.Invoke(value) is { } problem)
            {
                Notes.Add((SetupNoteKind.Error, problem));
                continue;
            }

            Answers[question.Id] = value;
            return SetupReply.Answer(value);
        }
    }

    public SetupReply<IReadOnlyList<string>> AskMany(SetupMultiQuestion question)
    {
        Asked.Add(question.Id);
        ManyQuestions[question.Id] = question;
        string input = Next(question.Id);
        if (input == Back)
            return SetupReply.Back<IReadOnlyList<string>>();

        IReadOnlyList<string> values = input.Length == 0
            ? question.Selected
            : input == "none" ? [] : [.. input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        foreach (string value in values.Where(value => question.Choices.All(choice => choice.Value != value)))
            throw new InvalidOperationException($"'{value}' is not a choice of '{question.Id}'.");

        Answers[question.Id] = string.Join(',', values);
        return SetupReply.Answer(values);
    }

    public SetupReply<bool> Confirm(string id, string text, bool defaultValue)
    {
        Asked.Add(id);
        string input = Next(id);
        if (input == Back)
            return SetupReply.Back<bool>();
        bool value = input.Length == 0 ? defaultValue : input is "y" or "yes" or "true";
        Answers[id] = value ? "yes" : "no";
        return SetupReply.Answer(value);
    }

    public SetupReply<string> AskSecret(string id, string text, bool required, bool hasCurrent)
    {
        Asked.Add(id);
        string value = Next(id);
        if (value == Back)
            return SetupReply.Back<string>();
        Answers[id] = value;
        return SetupReply.Answer(value);
    }

    public SetupWarningChoice Warn(string id, string text, bool canRetry)
    {
        Asked.Add("warn:" + id);
        Warnings.Add((id, text, canRetry));
        return Next(id) switch
        {
            "retry" => SetupWarningChoice.Retry,
            "back" or Back => SetupWarningChoice.Back,
            _ => SetupWarningChoice.Continue,
        };
    }

    public SetupReply<string> Review(IReadOnlyList<SetupReviewLine> lines)
    {
        Asked.Add("review");
        Reviews.Add(lines);
        string input = Next("review");
        return input == Back ? SetupReply.Back<string>() : SetupReply.Answer(input);
    }

    public void Note(SetupNoteKind kind, string text) => Notes.Add((kind, text));

    public void End(string summary) => Summary = summary;

    /// <summary>The input that goes back, like <c>Esc</c> on a terminal.</summary>
    public const string Back = "<";

    private string Next(string id) => _answers.TryGetValue(id, out Queue<string>? queue) && queue.Count > 0 ? queue.Dequeue() : "";
}
