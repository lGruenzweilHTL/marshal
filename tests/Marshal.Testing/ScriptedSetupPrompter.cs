using Marshal.Abstractions.Setup;

namespace Marshal.Testing;

/// <summary>
/// A prompter that answers from a script: per question id a list of inputs, used in turn. An empty input takes the default,
/// an invalid input is recorded as an error note and the next input is used, as a real prompter would ask again.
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

    /// <summary>Lines printed with <see cref="Note"/>.</summary>
    public List<(SetupNoteKind Kind, string Text)> Notes { get; } = [];

    public string? Title { get; private set; }

    public string? Summary { get; private set; }

    /// <summary>Scripts the inputs for <paramref name="id"/> (<c>y</c> / <c>n</c> for confirmations).</summary>
    public ScriptedSetupPrompter Script(string id, params string[] inputs)
    {
        _answers[id] = new Queue<string>(inputs);
        return this;
    }

    public void Begin(string title) => Title = title;

    public string Ask(SetupQuestion question)
    {
        Asked.Add(question.Id);
        Questions[question.Id] = question;
        while (true)
        {
            string input = Next(question.Id);
            string value = input.Length == 0 ? question.Default : input;
            if (question.Choices is { } choices && choices.All(choice => choice.Value != value))
                throw new InvalidOperationException($"'{value}' is not a choice of '{question.Id}'.");
            if (value.Length > 0 && question.Validate?.Invoke(value) is { } problem)
            {
                Notes.Add((SetupNoteKind.Error, problem));
                continue;
            }

            Answers[question.Id] = value;
            return value;
        }
    }

    public bool Confirm(string id, string text, bool defaultValue)
    {
        Asked.Add(id);
        string input = Next(id);
        bool value = input.Length == 0 ? defaultValue : input is "y" or "yes" or "true";
        Answers[id] = value ? "yes" : "no";
        return value;
    }

    public string AskSecret(string id, string text, bool required)
    {
        Asked.Add(id);
        string value = Next(id);
        Answers[id] = value;
        return value;
    }

    public void Note(SetupNoteKind kind, string text) => Notes.Add((kind, text));

    public void End(string summary) => Summary = summary;

    private string Next(string id) => _answers.TryGetValue(id, out Queue<string>? queue) && queue.Count > 0 ? queue.Dequeue() : "";
}
