using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>Home Assistant: its address and an administrator's access token. Empty address skips it.</summary>
internal sealed class HomeAssistantStep : ISetupStep
{
    public string Id => "homeAssistant";

    public bool AppliesTo(SetupDraft draft) => !draft.Demo;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) => SetupFlow.Run(
        fromEnd,
        () => SetupFlow.Ask(prompter, new SetupQuestion("haUrl", "Home Assistant URL") { Default = draft.HaUrl, Hint = "empty to skip", Validate = Validation.Url }, value =>
        {
            draft.HaUrl = value;
            if (value.Length == 0)
                draft.Secrets.Remove(SetupWizard.HaToken);
        }),
        () => draft.HaUrl.Length == 0
            ? SetupPart.Skip
            : SetupFlow.Secret(prompter, draft, SetupWizard.HaToken, "Home Assistant long-lived access token", required: true));

    public void Clear(SetupDraft draft)
    {
        draft.HaUrl = "";
        draft.Secrets.Remove(SetupWizard.HaToken);
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft) =>
        [new(Id, "Home Assistant", draft.HaUrl.Length == 0 ? "not connected" : $"{draft.HaUrl}, token {SetupFlow.SecretState(draft, SetupWizard.HaToken)}")];
}
