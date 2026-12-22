using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Api.Cli.Setup.Steps;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The questions of <c>marshal init</c> as an ordered list of <see cref="ISetupStep"/>: language, real or demo, Home Assistant,
/// models, how Marshal is reached, more services, then a review. The operator can go back from any question and any warning,
/// and change any answer in the review. Steps that do not apply to the final answers are cleared, so their answers are never
/// written. Every answer is checked as it is given (through the question's validator, which the prompter applies).
/// </summary>
internal sealed class SetupWizard
{
    public const string AnthropicKey = "anthropic_key";
    public const string OpenAiKey = "openai_key";
    public const string HaToken = "ha_token";
    public const string EmbeddingKey = "embedding_key";

    /// <summary>The ids of the questions that take a text, choice or yes/no answer (the keys of an answers file, the options of <c>--non-interactive</c>).</summary>
    public static readonly IReadOnlyList<string> AnswerIds =
    [
        "language", "provider", "modelEndpoint", "fastModel", "standardModel", "embeddingSource", "embeddingProvider", "embeddingEndpoint", "embeddingModel", "haUrl",
        "reach", "hostAddress", "httpPort", "httpsPort", "configEditor", "publicDomain", "proxyLocation", "proxyNetwork", "proxySubnet", "proxyAddress", "demo",
        "services",
        .. SetupServices.AnswerIds,
    ];

    /// <summary>The names of the secrets the wizard can ask for; their values are never taken from options.</summary>
    public static readonly IReadOnlyList<string> SecretNames =
    [
        AnthropicKey, OpenAiKey, HaToken, EmbeddingKey,
        .. SetupServices.SecretQuestions.Where(question => question.SecretSuffixKey is null).Select(question => question.SecretBase).Distinct(StringComparer.Ordinal),
    ];

    /// <summary>True for the name of a secret a service asks for, also one named after an item (<c>moonraker_voron</c>).</summary>
    public static bool IsSecretName(string name) =>
        SecretNames.Contains(name)
        || (Marshal.Abstractions.Secrets.SecretName.IsValid(name)
            && SetupServices.SecretQuestions.Any(question => question.SecretSuffixKey is not null && name.StartsWith(question.SecretBase, StringComparison.Ordinal) && name.Length > question.SecretBase.Length));

    public const string OllamaEndpoint = "http://ollama:11434";

    private readonly ISetupPrompter _prompter;
    private readonly ISetupStep[] _steps;
    private readonly SetupDraft? _initial;

    /// <param name="prompter">How the questions are asked.</param>
    /// <param name="probes">The tests of answers; without them nothing is tested.</param>
    /// <param name="host">What only the host knows; without it the wizard asks or uses safe defaults.</param>
    /// <param name="initial">The answers of an existing install: they are the defaults, so a question the operator passes keeps its value.</param>
    public SetupWizard(ISetupPrompter prompter, SetupProbes? probes = null, HostFacts? host = null, SetupDraft? initial = null)
    {
        _prompter = prompter;
        _initial = initial;
        _steps = CreateSteps(probes ?? SetupProbes.None, host ?? new HostFacts());
    }

    /// <summary>The ids of the steps, in the order they are asked.</summary>
    public static IReadOnlyList<string> StepIds => [.. CreateSteps(SetupProbes.None, new HostFacts()).Select(step => step.Id)];

    private static ISetupStep[] CreateSteps(SetupProbes probes, HostFacts host) =>
    [
        new LanguageStep(),
        new DemoStep(),
        new HomeAssistantStep(probes),
        new ModelsStep(probes, host),
        new ReachStep(host),
        new EditorStep(host),
        new ServicesStep(probes),
    ];

    public SetupDraft Run()
    {
        SetupDraft draft = _initial ?? new SetupDraft();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        Walk(draft, visited, start: 0, direction: 1);
        while (true)
        {
            IReadOnlyList<SetupReviewLine> lines = [.. _steps.Where(step => step.AppliesTo(draft)).SelectMany(step => step.Review(draft))];
            SetupReply<string> reply = _prompter.Review(lines);
            if (reply.IsBack)
            {
                // Back from the review asks the last question again, then comes back to the review.
                Walk(draft, visited, start: _steps.Length - 1, direction: -1);
                continue;
            }

            if (reply.Value.Length == 0)
                break;

            ISetupStep? chosen = _steps.FirstOrDefault(step => step.Id == reply.Value && step.AppliesTo(draft));
            if (chosen is not null && chosen.Run(draft, _prompter, fromEnd: false) == SetupStepResult.Done)
            {
                visited.Add(chosen.Id);
                ClearInapplicable(draft, visited);
                CatchUp(draft, visited);
            }

            ClearInapplicable(draft, visited);
        }

        ClearInapplicable(draft, visited);
        return draft;
    }

    // Runs the applicable steps from start; Back goes to the applicable step before, and stays at the first one.
    private void Walk(SetupDraft draft, HashSet<string> visited, int start, int direction)
    {
        int index = start;
        while (index < _steps.Length)
        {
            if (index < 0)
            {
                index = 0;
                direction = 1;
                continue;
            }

            ISetupStep step = _steps[index];
            if (!step.AppliesTo(draft))
            {
                index += direction;
                continue;
            }

            if (step.Run(draft, _prompter, fromEnd: direction < 0) == SetupStepResult.Back)
            {
                direction = -1;
                index--;
                continue;
            }

            visited.Add(step.Id);
            ClearInapplicable(draft, visited);
            direction = 1;
            index++;
        }
    }

    // After a change in the review, steps that now apply but were never asked are asked once.
    private void CatchUp(SetupDraft draft, HashSet<string> visited)
    {
        foreach (ISetupStep step in _steps)
        {
            if (!step.AppliesTo(draft) || visited.Contains(step.Id))
                continue;

            if (step.Run(draft, _prompter, fromEnd: false) == SetupStepResult.Back)
                return;

            visited.Add(step.Id);
            ClearInapplicable(draft, visited);
        }
    }

    private void ClearInapplicable(SetupDraft draft, HashSet<string> visited)
    {
        foreach (ISetupStep step in _steps.Where(step => !step.AppliesTo(draft)))
        {
            step.Clear(draft);
            visited.Remove(step.Id);
        }
    }
}
