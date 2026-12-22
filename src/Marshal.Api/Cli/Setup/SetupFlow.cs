using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>What one question of a step did.</summary>
internal enum SetupPart
{
    /// <summary>Answered: go on.</summary>
    Next,

    /// <summary>The operator went back.</summary>
    Back,

    /// <summary>The question does not apply to the answers so far: pass it in whichever direction the operator is going.</summary>
    Skip,
}

/// <summary>
/// Runs the questions of a step as a list: <c>Esc</c> at a question goes to the one before it, skipping those that do not apply,
/// and out of the step from the first one. Also the small helpers to turn a reply into a draft change.
/// </summary>
internal static class SetupFlow
{
    public const string SecretSet = "set";

    public static SetupStepResult Run(bool fromEnd, params Func<SetupPart>[] parts)
    {
        int index = fromEnd ? parts.Length - 1 : 0;
        int direction = fromEnd ? -1 : 1;
        while (index < parts.Length)
        {
            if (index < 0)
                return SetupStepResult.Back;

            switch (parts[index]())
            {
                case SetupPart.Next:
                    direction = 1;
                    index++;
                    break;
                case SetupPart.Back:
                    direction = -1;
                    index--;
                    break;
                default:
                    index += direction;
                    break;
            }
        }

        return SetupStepResult.Done;
    }

    public static SetupPart Ask(ISetupPrompter prompter, SetupQuestion question, Action<string> store)
    {
        SetupReply<string> reply = prompter.Ask(question);
        if (reply.IsBack)
            return SetupPart.Back;
        store(reply.Value);
        return SetupPart.Next;
    }

    public static SetupPart Confirm(ISetupPrompter prompter, string id, string text, bool current, Action<bool> store)
    {
        SetupReply<bool> reply = prompter.Confirm(id, text, current);
        if (reply.IsBack)
            return SetupPart.Back;
        store(reply.Value);
        return SetupPart.Next;
    }

    /// <summary>
    /// Asks for a secret. Enter on an empty input keeps the value typed before (or skips an optional secret that was not given).
    /// The value is never shown, not even as a default.
    /// </summary>
    public static SetupPart Secret(ISetupPrompter prompter, SetupDraft draft, string name, string text, bool required)
    {
        bool hasCurrent = draft.Secrets.ContainsKey(name);
        SetupReply<string> reply = prompter.AskSecret(name, text, required && !hasCurrent, hasCurrent);
        if (reply.IsBack)
            return SetupPart.Back;
        if (reply.Value.Length > 0)
            draft.Secrets[name] = reply.Value;
        return SetupPart.Next;
    }

    /// <summary>How a secret appears in the review: that it is set, never its value.</summary>
    public static string SecretState(SetupDraft draft, string name) => draft.Secrets.ContainsKey(name) ? SecretSet : "not set";
}
