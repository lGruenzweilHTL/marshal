using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>Where Marshal is reached: the public domain and the trusted proxies.</summary>
internal sealed class ReachStep : ISetupStep
{
    public string Id => "reach";

    public bool AppliesTo(SetupDraft draft) => true;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) => SetupFlow.Run(
        fromEnd,
        () => SetupFlow.Ask(prompter, new SetupQuestion("publicDomain", "Public domain of Marshal") { Default = draft.PublicDomain, Hint = "for example marshal.example.com; empty if you only use it on the LAN", Validate = Validation.Domain }, value => draft.PublicDomain = value),
        () => draft.PublicDomain.Length == 0
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("trustedProxies", "Trusted reverse proxies") { Default = string.Join(", ", draft.TrustedProxies), Hint = "addresses or CIDR networks, comma separated; empty if none", Validate = Validation.Proxies }, value => draft.TrustedProxies = Validation.SplitList(value)));

    public void Clear(SetupDraft draft)
    {
        draft.PublicDomain = "";
        draft.TrustedProxies = [];
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft) =>
        [new(Id, "Public domain", draft.PublicDomain.Length == 0 ? "none (LAN only)" : draft.PublicDomain)];
}
