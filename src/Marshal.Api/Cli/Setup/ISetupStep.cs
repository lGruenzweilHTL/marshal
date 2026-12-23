using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>What a step did: finished its questions, or the operator went back from its first one.</summary>
internal enum SetupStepResult
{
    Done,
    Back,
}

/// <summary>
/// One group of questions of the wizard. The wizard runs the applicable steps in order; the draft holds all answers, so a step
/// that runs again shows its earlier answers as defaults. A step is one class, so another step is added to the list in
/// <see cref="SetupWizard"/> without touching the others.
/// </summary>
internal interface ISetupStep
{
    /// <summary>Stable name; the id of the review lines of the step.</summary>
    string Id { get; }

    /// <summary>False when the answers so far make the questions of this step meaningless (demo skips Home Assistant).</summary>
    bool AppliesTo(SetupDraft draft);

    /// <summary>
    /// Asks the questions. Going back from the first one returns <see cref="SetupStepResult.Back"/>. With <paramref name="fromEnd"/>
    /// the operator came back from the next step, so the step starts at its last question that applies.
    /// </summary>
    SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd);

    /// <summary>Removes the answers of this step from the draft, including its secrets.</summary>
    void Clear(SetupDraft draft);

    /// <summary>The lines of the review for the current answers, without secret values.</summary>
    IEnumerable<SetupReviewLine> Review(SetupDraft draft);
}
