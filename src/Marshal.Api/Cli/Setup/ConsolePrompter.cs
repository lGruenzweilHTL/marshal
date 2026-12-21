using System.Globalization;
using System.Text;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The interactive wizard on a terminal. On a color terminal choices move with the arrow keys and answered questions
/// collapse into one line; otherwise the same lines appear as numbered prompts. Secrets are typed hidden.
/// </summary>
internal sealed class ConsolePrompter(ITerminal terminal) : ISetupPrompter
{
    private readonly TerminalRenderer _view = new(terminal);

    public void Begin(string title) => _view.Title(title);

    public string Ask(SetupQuestion question) => question.Choices is { Count: > 0 } ? AskChoice(question, question.Choices) : AskText(question);

    public bool Confirm(string id, string text, bool defaultValue)
    {
        _view.Gap();
        _view.Open(text);
        int lines = 1;
        while (true)
        {
            _view.Prompt($"y/n [{(defaultValue ? "Y/n" : "y/N")}]: ");
            string input = ReadLine().Trim().ToLowerInvariant();
            lines++;
            if (input.Length == 0 || input is "y" or "yes" or "n" or "no")
            {
                bool value = input.Length == 0 ? defaultValue : input[0] == 'y';
                Collapse(lines);
                _view.Answered(text, value ? "yes" : "no");
                return value;
            }

            _view.Error("Answer y or n.");
            lines++;
        }
    }

    public string AskSecret(string id, string text, bool required)
    {
        _view.Gap();
        _view.Open(text);
        int lines = 1;
        while (true)
        {
            string value = ReadSecret();
            lines++;
            if (value.Length == 0 && required)
            {
                _view.Error("A value is required.");
                lines++;
                continue;
            }

            Collapse(lines);
            if (value.Length == 0)
                _view.Skipped(text);
            else
                _view.Answered(text, "••••••");
            return value;
        }
    }

    public void Note(SetupNoteKind kind, string text)
    {
        switch (kind)
        {
            case SetupNoteKind.Warning:
                _view.Warning(text);
                break;
            case SetupNoteKind.Error:
                _view.Error(text);
                break;
            default:
                _view.Info(text);
                break;
        }
    }

    public void End(string summary) => _view.Summary(summary);

    private string AskText(SetupQuestion question)
    {
        _view.Gap();
        _view.Open(question.Text);
        int lines = 1;
        string? help = question.Hint;
        if (question.Default.Length > 0)
            help = help is null ? $"default: {question.Default}" : $"{help} (default: {question.Default})";
        if (help is not null)
        {
            _view.Muted(help);
            lines++;
        }

        while (true)
        {
            _view.Prompt("> ");
            string input = ReadLine().Trim();
            lines++;
            string value = input.Length == 0 ? question.Default : input;
            if (value.Length == 0 && question.Required)
            {
                _view.Error("A value is required.");
                lines++;
                continue;
            }

            if (value.Length > 0 && question.Validate?.Invoke(value) is { } problem)
            {
                _view.Error(problem);
                lines++;
                continue;
            }

            Collapse(lines);
            if (value.Length == 0)
                _view.Skipped(question.Text);
            else
                _view.Answered(question.Text, value);
            return value;
        }
    }

    private string AskChoice(SetupQuestion question, IReadOnlyList<SetupChoice> choices)
    {
        _view.Gap();
        _view.Open(question.Text);
        int current = Math.Max(0, choices.ToList().FindIndex(choice => choice.Value == question.Default));
        return _view.CanRedraw ? PickWithArrows(question, choices, current) : PickByNumber(question, choices, current);
    }

    private string PickWithArrows(SetupQuestion question, IReadOnlyList<SetupChoice> choices, int current)
    {
        Draw(choices, current);
        while (true)
        {
            TerminalKey key = terminal.ReadKey();
            if (key.Kind == TerminalKeyKind.Enter)
                break;

            int next = key.Kind switch
            {
                TerminalKeyKind.Up => Math.Max(0, current - 1),
                TerminalKeyKind.Down => Math.Min(choices.Count - 1, current + 1),
                _ => current,
            };
            if (next == current)
                continue;

            current = next;
            _view.Rewind(choices.Count);
            Draw(choices, current);
        }

        _view.Rewind(choices.Count + 1);
        _view.Answered(question.Text, choices[current].Label);
        return choices[current].Value;
    }

    private void Draw(IReadOnlyList<SetupChoice> choices, int current)
    {
        for (int i = 0; i < choices.Count; i++)
            _view.ChoiceEntry(choices[i].Label, i == current);
    }

    private string PickByNumber(SetupQuestion question, IReadOnlyList<SetupChoice> choices, int current)
    {
        for (int i = 0; i < choices.Count; i++)
            _view.Gutter($"{i + 1}) {choices[i].Label}");

        int lines = choices.Count + 1;
        while (true)
        {
            _view.Prompt($"Choose 1-{choices.Count} [{current + 1}]: ");
            string input = ReadLine().Trim();
            lines++;
            int index = current;
            if (input.Length > 0 && (!int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number < 1 || number > choices.Count))
            {
                _view.Error($"Enter a number from 1 to {choices.Count}.");
                lines++;
                continue;
            }

            if (input.Length > 0)
                index = int.Parse(input, CultureInfo.InvariantCulture) - 1;

            Collapse(lines);
            _view.Answered(question.Text, choices[index].Label);
            return choices[index].Value;
        }
    }

    // A line typed in a terminal is echoed with its line break; piped input is not, so the break is written here.
    private string ReadLine()
    {
        string? line = terminal.ReadLine() ?? throw new EndOfStreamException("The input ended before the wizard was done.");
        if (!terminal.IsInteractive)
            terminal.Write("\n");
        return line;
    }

    // Typed with a terminal, one key at a time and shown as bullets; piped, one line.
    private string ReadSecret()
    {
        _view.Prompt("");
        if (!terminal.IsInteractive)
        {
            _view.Write("> ");
            return ReadLine();
        }

        var value = new StringBuilder();
        while (true)
        {
            TerminalKey key = terminal.ReadKey();
            switch (key.Kind)
            {
                case TerminalKeyKind.Enter:
                    _view.Write("\n");
                    return value.ToString();
                case TerminalKeyKind.Backspace when value.Length > 0:
                    value.Length--;
                    _view.Write("\b \b");
                    break;
                case TerminalKeyKind.Character:
                    value.Append(key.Character);
                    _view.Write("•");
                    break;
            }
        }
    }

    // On a color terminal the question and its prompt lines are replaced by the one-line answer.
    private void Collapse(int lines)
    {
        if (_view.CanRedraw)
            _view.Rewind(lines);
    }
}
