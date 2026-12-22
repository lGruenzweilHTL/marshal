using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>Real or demo instance. Demo simulates only what is not configured, so it skips Home Assistant and the services.</summary>
internal sealed class DemoStep : ISetupStep
{
    public string Id => "demo";

    public bool AppliesTo(SetupDraft draft) => true;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) =>
        SetupFlow.Run(fromEnd, () => SetupFlow.Confirm(prompter, "demo", "Demo mode (simulated devices and sample data)?", draft.Demo, value => draft.Demo = value));

    public void Clear(SetupDraft draft)
    {
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft) =>
        [new(Id, "Demo instance", draft.Demo ? "yes" : "no")];
}
