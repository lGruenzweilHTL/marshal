using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The non-interactive wizard: answers come from options and an answers file (by question id), secrets only from files or
/// standard input (by secret name). Asks nothing; uses defaults for missing answers and collects what is missing or invalid.
/// </summary>
internal sealed class AnswersPrompter(IReadOnlyDictionary<string, string> answers, IReadOnlyDictionary<string, string> secrets) : ISetupPrompter
{
    private readonly List<string> _missing = [];
    private readonly List<string> _problems = [];

    /// <summary>Required answers and secrets nobody gave, each with the way to give it.</summary>
    public IReadOnlyList<string> Missing => _missing;

    /// <summary>Answers that were given but are not valid. Never contains a secret value.</summary>
    public IReadOnlyList<string> Problems => _problems;

    public void Begin(string title)
    {
    }

    public string Ask(SetupQuestion question)
    {
        if (!answers.TryGetValue(question.Id, out string? given) || given.Length == 0)
        {
            if (question.Required && question.Default.Length == 0)
                _missing.Add($"{question.Id}: {question.Text} (--{Options.Name(question.Id)} <value> or in the answers file)");
            return question.Default;
        }

        if (question.Choices is { } choices && choices.All(choice => choice.Value != given))
        {
            _problems.Add($"{question.Id}: '{given}' is not one of {string.Join(", ", choices.Select(choice => choice.Value))}.");
            return question.Default;
        }

        if (question.Validate?.Invoke(given) is { } problem)
        {
            _problems.Add($"{question.Id}: {problem}");
            return question.Default;
        }

        return given;
    }

    public bool Confirm(string id, string text, bool defaultValue)
    {
        if (!answers.TryGetValue(id, out string? given) || given.Length == 0)
            return defaultValue;

        switch (given.ToLowerInvariant())
        {
            case "true" or "yes" or "y":
                return true;
            case "false" or "no" or "n":
                return false;
            default:
                _problems.Add($"{id}: '{given}' is not yes or no.");
                return defaultValue;
        }
    }

    public string AskSecret(string id, string text, bool required)
    {
        if (answers.ContainsKey(id))
            _problems.Add($"{id}: a secret is never taken from an option or the answers file; use --secret {id}=@<file> (or {id}=- for standard input).");

        if (secrets.TryGetValue(id, out string? value) && value.Length > 0)
            return value;

        if (required)
            _missing.Add($"secret {id}: {text} (--secret {id}=@<file>)");
        return "";
    }

    public void Note(SetupNoteKind kind, string text)
    {
    }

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
