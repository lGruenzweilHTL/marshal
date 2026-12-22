using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The non-interactive wizard: answers come from options and an answers file (by question id), secrets only from files or
/// standard input (by secret name). Asks nothing and never goes back; uses defaults for missing answers and collects what is
/// missing or invalid. A warning is shown and accepted, because nobody can decide.
/// </summary>
internal sealed class AnswersPrompter(IReadOnlyDictionary<string, string> answers, IReadOnlyDictionary<string, string> secrets, ISetupPrompter? output = null) : ISetupPrompter
{
    private readonly List<string> _missing = [];
    private readonly List<string> _problems = [];
    private readonly HashSet<string> _asked = [];

    /// <summary>Required answers and secrets nobody gave, each with the way to give it.</summary>
    public IReadOnlyList<string> Missing => _missing;

    /// <summary>Answers that were given but are not valid. Never contains a secret value.</summary>
    public IReadOnlyList<string> Problems => _problems;

    /// <summary>Answers that were given but belong to no question the wizard asked (a Home Assistant address for a demo instance).</summary>
    public IReadOnlyList<string> Ignored => [.. answers.Keys.Where(id => !_asked.Contains(id)).Order(StringComparer.Ordinal)];

    public void Begin(string title)
    {
    }

    public SetupReply<string> Ask(SetupQuestion question)
    {
        _asked.Add(question.Id);
        if (!answers.TryGetValue(question.Id, out string? given) || given.Length == 0)
        {
            if (question.Required && question.Default.Length == 0)
                _missing.Add($"{question.Id}: {question.Text} (--{Options.Name(question.Id)} <value> or in the answers file)");
            return SetupReply.Answer(question.Default);
        }

        if (question.Choices is { } choices && !question.AllowCustom && choices.All(choice => choice.Value != given))
        {
            _problems.Add($"{question.Id}: '{given}' is not one of {string.Join(", ", choices.Select(choice => choice.Value))}.");
            return SetupReply.Answer(question.Default);
        }

        if (question.Validate?.Invoke(given) is { } problem)
        {
            _problems.Add($"{question.Id}: {problem}");
            return SetupReply.Answer(question.Default);
        }

        return SetupReply.Answer(given);
    }

    public SetupReply<IReadOnlyList<string>> AskMany(SetupMultiQuestion question)
    {
        _asked.Add(question.Id);
        if (!answers.TryGetValue(question.Id, out string? given) || given.Length == 0)
            return SetupReply.Answer(question.Selected);

        if (given.Equals("none", StringComparison.OrdinalIgnoreCase))
            return SetupReply.Answer<IReadOnlyList<string>>([]);

        string[] values = given.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] unknown = [.. values.Where(value => question.Choices.All(choice => choice.Value != value))];
        if (unknown.Length > 0)
        {
            _problems.Add($"{question.Id}: '{string.Join(", ", unknown)}' is not one of {string.Join(", ", question.Choices.Select(choice => choice.Value))}.");
            return SetupReply.Answer(question.Selected);
        }

        return SetupReply.Answer<IReadOnlyList<string>>([.. question.Choices.Where(choice => values.Contains(choice.Value)).Select(choice => choice.Value)]);
    }

    public SetupReply<bool> Confirm(string id, string text, bool defaultValue)
    {
        _asked.Add(id);
        if (!answers.TryGetValue(id, out string? given) || given.Length == 0)
            return SetupReply.Answer(defaultValue);

        switch (given.ToLowerInvariant())
        {
            case "true" or "yes" or "y":
                return SetupReply.Answer(true);
            case "false" or "no" or "n":
                return SetupReply.Answer(false);
            default:
                _problems.Add($"{id}: '{given}' is not yes or no.");
                return SetupReply.Answer(defaultValue);
        }
    }

    public SetupReply<string> AskSecret(string id, string text, bool required, bool hasCurrent)
    {
        _asked.Add(id);
        if (answers.ContainsKey(id))
            _problems.Add($"{id}: a secret is never taken from an option or the answers file; use --secret {id}=@<file> (or {id}=- for standard input).");

        if (secrets.TryGetValue(id, out string? value) && value.Length > 0)
            return SetupReply.Answer(value);

        if (required)
            _missing.Add($"secret {id}: {text} (--secret {id}=@<file>)");
        return SetupReply.Answer("");
    }

    public SetupWarningChoice Warn(string id, string text, bool canRetry)
    {
        output?.Note(SetupNoteKind.Warning, text);
        return SetupWarningChoice.Continue;
    }

    public SetupReply<string> Review(IReadOnlyList<SetupReviewLine> lines) => SetupReply.Answer("");

    public void Note(SetupNoteKind kind, string text) => output?.Note(kind, text);

    public void End(string summary)
    {
    }

    /// <summary>How question ids appear as options.</summary>
    internal static class Options
    {
        /// <summary><c>haUrl</c> → <c>ha-url</c>, <c>ha_token</c> → <c>ha-token</c>.</summary>
        public static string Name(string id) =>
            string.Concat(id.Select((c, i) => char.IsUpper(c) ? (i > 0 ? "-" : "") + char.ToLowerInvariant(c) : c == '_' ? "-" : c.ToString()));
    }
}
