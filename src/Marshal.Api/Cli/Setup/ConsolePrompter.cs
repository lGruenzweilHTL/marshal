using System.Globalization;
using System.Text;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The interactive wizard on a terminal. On a color terminal choices move with the arrow keys and answered questions
/// collapse into one line; otherwise the same lines appear as numbered prompts. <c>Esc</c> goes back one question, and so does
/// the input <c>&lt;</c> (also without a terminal, where only lines can be read). Secrets are typed hidden.
/// </summary>
internal sealed class ConsolePrompter(ITerminal terminal) : ISetupPrompter
{
    /// <summary>The input that goes back when no <c>Esc</c> key can be read.</summary>
    public const string BackInput = "<";

    private const string CustomValue = "\u0001custom";

    private readonly TerminalRenderer _view = new(terminal);

    public void Begin(string title) => _view.Title(title);

    public SetupReply<string> Ask(SetupQuestion question) =>
        question.Choices is { Count: > 0 } ? AskChoice(question) : AskText(question);

    public SetupReply<IReadOnlyList<string>> AskMany(SetupMultiQuestion question)
    {
        _view.Gap();
        _view.Open(question.Text);
        int lines = 1;
        if (question.Hint is not null)
        {
            _view.Muted(question.Hint);
            lines++;
        }

        bool[] ticked = [.. question.Choices.Select(choice => question.Selected.Contains(choice.Value))];
        SetupReply<IReadOnlyList<string>> reply = _view.CanRedraw ? PickManyWithArrows(question, ticked, lines) : PickManyByNumber(question, ticked, lines);
        if (reply.IsBack)
            return reply;

        string answer = reply.Value.Count == 0 ? "none" : string.Join(", ", question.Choices.Where(choice => reply.Value.Contains(choice.Value)).Select(choice => choice.Label));
        _view.Answered(question.Text, answer);
        return reply;
    }

    private SetupReply<IReadOnlyList<string>> PickManyWithArrows(SetupMultiQuestion question, bool[] ticked, int header)
    {
        int current = 0;
        DrawMany(question, ticked, current);
        while (true)
        {
            TerminalKey key = terminal.ReadKey();
            if (key.Kind == TerminalKeyKind.Enter)
                break;
            if (key.Kind == TerminalKeyKind.Escape || key is { Kind: TerminalKeyKind.Character, Character: '<' })
            {
                _view.Rewind(question.Choices.Count + 1 + header);
                return SetupReply.Back<IReadOnlyList<string>>();
            }

            if (key is { Kind: TerminalKeyKind.Character, Character: ' ' })
                ticked[current] = !ticked[current];
            else if (key.Kind == TerminalKeyKind.Up)
                current = Math.Max(0, current - 1);
            else if (key.Kind == TerminalKeyKind.Down)
                current = Math.Min(question.Choices.Count - 1, current + 1);
            else
                continue;

            _view.Rewind(question.Choices.Count + 1);
            DrawMany(question, ticked, current);
        }

        _view.Rewind(question.Choices.Count + 1 + header);
        return SetupReply.Answer<IReadOnlyList<string>>(Ticked(question, ticked));
    }

    private void DrawMany(SetupMultiQuestion question, bool[] ticked, int current)
    {
        for (int i = 0; i < question.Choices.Count; i++)
            _view.CheckEntry(question.Choices[i].Label, i == current, ticked[i]);
        _view.Muted("space ticks, enter confirms, esc goes back");
    }

    private SetupReply<IReadOnlyList<string>> PickManyByNumber(SetupMultiQuestion question, bool[] ticked, int header)
    {
        int count = question.Choices.Count;
        for (int i = 0; i < count; i++)
            _view.Gutter($"{i + 1}) {(ticked[i] ? "[x]" : "[ ]")} {question.Choices[i].Label}");

        int lines = header + count;
        while (true)
        {
            _view.Prompt($"Numbers, for example 1,3 (Enter keeps the marked ones, none clears; {BackInput} goes back): ");
            string? input = ReadInput(echo: true)?.Trim();
            lines++;
            if (input is null)
            {
                Collapse(lines);
                return SetupReply.Back<IReadOnlyList<string>>();
            }

            bool[] picked = ticked;
            if (input.Length > 0)
            {
                if (!input.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    string[] parts = input.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
                    picked = new bool[count];
                    bool valid = true;
                    foreach (string part in parts)
                    {
                        if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= 1 && number <= count)
                            picked[number - 1] = true;
                        else
                            valid = false;
                    }

                    if (!valid || parts.Length == 0)
                    {
                        _view.Error($"Enter numbers from 1 to {count}, separated by commas, or none.");
                        lines++;
                        continue;
                    }
                }
                else
                {
                    picked = new bool[count];
                }
            }

            Collapse(lines);
            return SetupReply.Answer<IReadOnlyList<string>>(Ticked(question, picked));
        }
    }

    private static List<string> Ticked(SetupMultiQuestion question, bool[] ticked) =>
        [.. question.Choices.Where((_, index) => ticked[index]).Select(choice => choice.Value)];

    public SetupReply<bool> Confirm(string id, string text, bool defaultValue)
    {
        _view.Gap();
        _view.Open(text);
        int lines = 1;
        while (true)
        {
            _view.Prompt($"y/n [{(defaultValue ? "Y/n" : "y/N")}]: ");
            string? input = ReadInput(echo: true)?.Trim().ToLowerInvariant();
            lines++;
            if (input is null)
            {
                Collapse(lines);
                return SetupReply.Back<bool>();
            }

            if (input.Length == 0 || input is "y" or "yes" or "n" or "no")
            {
                bool value = input.Length == 0 ? defaultValue : input[0] == 'y';
                Collapse(lines);
                _view.Answered(text, value ? "yes" : "no");
                return SetupReply.Answer(value);
            }

            _view.Error("Answer y or n.");
            lines++;
        }
    }

    public SetupReply<string> AskSecret(string id, string text, bool required, bool hasCurrent)
    {
        _view.Gap();
        _view.Open(text);
        int lines = 1;
        if (hasCurrent)
        {
            _view.Muted("Enter keeps the value you gave before");
            lines++;
        }

        while (true)
        {
            string? value = ReadSecret();
            lines++;
            if (value is null)
            {
                Collapse(lines);
                return SetupReply.Back<string>();
            }

            if (value.Length == 0 && required && !hasCurrent)
            {
                _view.Error("A value is required.");
                lines++;
                continue;
            }

            Collapse(lines);
            if (value.Length == 0 && !hasCurrent)
                _view.Skipped(text);
            else
                _view.Answered(text, "••••••");
            return SetupReply.Answer(value);
        }
    }

    public SetupWarningChoice Warn(string id, string text, bool canRetry)
    {
        _view.Warning(text);
        List<SetupChoice> choices = [new("continue", "Continue")];
        if (canRetry)
            choices.Add(new("retry", "Try again"));
        choices.Add(new("back", "Go back"));
        SetupReply<string> reply = Pick(new SetupQuestion($"warn:{id}", "What now?") { Choices = choices, Default = "continue" }, choices);
        return reply.IsBack ? SetupWarningChoice.Back : reply.Value switch
        {
            "retry" => SetupWarningChoice.Retry,
            "back" => SetupWarningChoice.Back,
            _ => SetupWarningChoice.Continue,
        };
    }

    public SetupReply<string> Review(IReadOnlyList<SetupReviewLine> lines)
    {
        _view.Gap();
        _view.Info("Review. Choose a line to change it, or write the files.");
        List<SetupChoice> choices = [.. lines.Select((line, index) => new SetupChoice(index.ToString(CultureInfo.InvariantCulture), $"{line.Label}: {line.Value}"))];
        const string Write = "write";
        choices.Add(new SetupChoice(Write, "Write the files"));
        SetupReply<string> reply = Pick(new SetupQuestion("review", "Everything right?") { Choices = choices, Default = Write }, choices);
        if (reply.IsBack)
            return SetupReply.Back<string>();
        return reply.Value == Write ? SetupReply.Answer("") : SetupReply.Answer(lines[int.Parse(reply.Value, CultureInfo.InvariantCulture)].Id);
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

    private SetupReply<string> AskText(SetupQuestion question)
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
            string? input = ReadInput(echo: true)?.Trim();
            lines++;
            if (input is null)
            {
                Collapse(lines);
                return SetupReply.Back<string>();
            }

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
            return SetupReply.Answer(value);
        }
    }

    private SetupReply<string> AskChoice(SetupQuestion question)
    {
        List<SetupChoice> choices = [.. question.Choices!];
        // An earlier answer that is not a choice (a model typed by hand) stays selectable.
        if (question.AllowCustom && question.Default.Length > 0 && choices.All(choice => choice.Value != question.Default))
            choices.Insert(0, new SetupChoice(question.Default, question.Default));
        if (question.AllowCustom)
            choices.Add(new SetupChoice(CustomValue, "Other…"));

        SetupReply<string> picked = Pick(question, choices);
        if (picked.IsBack || picked.Value != CustomValue)
            return picked;

        return AskText(question with { Choices = null, Required = true });
    }

    // One of the choices: arrow keys on a color terminal, numbers otherwise. Back is Esc or the input "<".
    private SetupReply<string> Pick(SetupQuestion question, IReadOnlyList<SetupChoice> choices)
    {
        _view.Gap();
        _view.Open(question.Text);
        int current = Math.Max(0, choices.ToList().FindIndex(choice => choice.Value == question.Default));
        return _view.CanRedraw ? PickWithArrows(question, choices, current) : PickByNumber(question, choices, current);
    }

    private SetupReply<string> PickWithArrows(SetupQuestion question, IReadOnlyList<SetupChoice> choices, int current)
    {
        Draw(choices, current);
        while (true)
        {
            TerminalKey key = terminal.ReadKey();
            if (key.Kind == TerminalKeyKind.Enter)
                break;
            if (key.Kind == TerminalKeyKind.Escape || key is { Kind: TerminalKeyKind.Character, Character: '<' })
            {
                _view.Rewind(choices.Count + 1);
                return SetupReply.Back<string>();
            }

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
        if (choices[current].Value != CustomValue)
            _view.Answered(question.Text, choices[current].Label);
        return SetupReply.Answer(choices[current].Value);
    }

    private void Draw(IReadOnlyList<SetupChoice> choices, int current)
    {
        for (int i = 0; i < choices.Count; i++)
            _view.ChoiceEntry(choices[i].Label, i == current);
    }

    private SetupReply<string> PickByNumber(SetupQuestion question, IReadOnlyList<SetupChoice> choices, int current)
    {
        for (int i = 0; i < choices.Count; i++)
            _view.Gutter($"{i + 1}) {choices[i].Label}");

        int lines = choices.Count + 1;
        while (true)
        {
            _view.Prompt($"Choose 1-{choices.Count} [{current + 1}] ({BackInput} goes back): ");
            string? input = ReadInput(echo: true)?.Trim();
            lines++;
            if (input is null)
            {
                Collapse(lines);
                return SetupReply.Back<string>();
            }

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
            if (choices[index].Value != CustomValue)
                _view.Answered(question.Text, choices[index].Label);
            return SetupReply.Answer(choices[index].Value);
        }
    }

    // One line of input; null goes back. With a terminal the keys are read one at a time, so Esc works; piped input is one line
    // and "<" goes back. A line typed in a terminal is echoed by the keys loop; piped input is not, so the break is written here.
    private string? ReadInput(bool echo)
    {
        if (!terminal.IsInteractive)
        {
            string line = terminal.ReadLine() ?? throw new EndOfStreamException("The input ended before the wizard was done.");
            terminal.Write("\n");
            return line.Trim() == BackInput ? null : line;
        }

        var value = new StringBuilder();
        while (true)
        {
            TerminalKey key = terminal.ReadKey();
            switch (key.Kind)
            {
                case TerminalKeyKind.Enter:
                    terminal.Write("\n");
                    return value.ToString().Trim() == BackInput ? null : value.ToString();
                case TerminalKeyKind.Escape:
                    terminal.Write("\n");
                    return null;
                case TerminalKeyKind.Backspace when value.Length > 0:
                    value.Length--;
                    terminal.Write("\b \b");
                    break;
                case TerminalKeyKind.Character:
                    value.Append(key.Character);
                    if (echo)
                        terminal.Write(key.Character.ToString());
                    break;
            }
        }
    }

    // Typed with a terminal, one key at a time and shown as bullets; piped, one line. Null goes back.
    private string? ReadSecret()
    {
        _view.Prompt("");
        if (!terminal.IsInteractive)
        {
            _view.Write("> ");
            return ReadInput(echo: false);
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
                case TerminalKeyKind.Escape:
                    _view.Write("\n");
                    return null;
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
