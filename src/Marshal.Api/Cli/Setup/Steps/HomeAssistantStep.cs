using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>Home Assistant: its address and an administrator's access token. Empty address skips it.</summary>
internal sealed class HomeAssistantStep(SetupProbes probes) : ISetupStep
{
    public string Id => "homeAssistant";

    public bool AppliesTo(SetupDraft draft) => !draft.Demo;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) => SetupFlow.Run(
        fromEnd,
        () => UrlAnswers.Ask(prompter, new SetupQuestion("haUrl", "Home Assistant URL") { Default = draft.HaUrl, Hint = "empty to skip", Validate = Validation.Url }, value =>
        {
            draft.HaUrl = value;
            if (value.Length == 0)
            {
                draft.Secrets.Remove(SetupWizard.HaToken);
                draft.HaTimeZone = "";
            }
        }),
        () => draft.HaUrl.Length == 0
            ? SetupPart.Skip
            : SetupFlow.Secret(prompter, draft, SetupWizard.HaToken, "Home Assistant long-lived access token", required: true),
        () => draft.HaUrl.Length == 0
            ? SetupPart.Skip
            : SetupProbing.Run(prompter, draft, "ha", SetupProbing.Key("ha", draft.HaUrl, draft.Secrets.GetValueOrDefault(SetupWizard.HaToken, "")), probes.HomeAssistant, result => draft.HaTimeZone = result.TimeZone ?? ""));

    public void Clear(SetupDraft draft)
    {
        draft.HaUrl = "";
        draft.HaTimeZone = "";
        draft.Secrets.Remove(SetupWizard.HaToken);
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft) =>
        [new(Id, "Home Assistant", draft.HaUrl.Length == 0 ? "not connected" : $"{draft.HaUrl}, token {SetupFlow.SecretState(draft, SetupWizard.HaToken)}")];
}
