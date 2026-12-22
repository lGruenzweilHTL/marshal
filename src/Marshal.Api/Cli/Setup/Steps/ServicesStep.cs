using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>The login provider and web search. Becomes the "Connect more services?" step.</summary>
internal sealed class ServicesStep : ISetupStep
{
    private static readonly SetupChoice[] _logins = [new("local", "Local account (passkey and password)"), new("oidc", "Single sign-on (OpenID Connect)")];

    public string Id => "services";

    public bool AppliesTo(SetupDraft draft) => !draft.Demo;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) => SetupFlow.Run(
        fromEnd,
        () => SetupFlow.Ask(prompter, new SetupQuestion("loginProvider", "Login") { Choices = _logins, Default = draft.LoginProvider }, value =>
        {
            draft.LoginProvider = value;
            if (value == "local")
                ClearOidc(draft);
        }),
        () => draft.LoginProvider != "oidc"
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("oidcAuthority", "OpenID Connect issuer URL") { Default = draft.OidcAuthority, Required = true, Hint = "for example https://auth.example.com/application/o/marshal/", Validate = Validation.Url }, value => draft.OidcAuthority = value),
        () => draft.LoginProvider != "oidc"
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("oidcClientId", "Client id") { Default = draft.OidcClientId.Length > 0 ? draft.OidcClientId : "marshal", Required = true }, value => draft.OidcClientId = value),
        () => draft.LoginProvider != "oidc"
            ? SetupPart.Skip
            : SetupFlow.Secret(prompter, draft, SetupWizard.OidcClient, "Client secret", required: true),
        () => draft.LoginProvider != "oidc"
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("oidcAdminGroup", "Group whose members are administrators") { Default = draft.OidcAdminGroup.Length > 0 ? draft.OidcAdminGroup : "marshal-admins", Required = true }, value => draft.OidcAdminGroup = value),
        () => UrlAnswers.Ask(prompter, new SetupQuestion("searxngUrl", "SearXNG URL for web search") { Default = draft.SearxngUrl, Hint = "empty to skip", Validate = Validation.Url }, value => draft.SearxngUrl = value));

    public void Clear(SetupDraft draft)
    {
        draft.LoginProvider = "local";
        ClearOidc(draft);
        draft.SearxngUrl = "";
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft) =>
    [
        new(Id, "Login", draft.LoginProvider == "oidc" ? $"single sign-on at {draft.OidcAuthority}" : "local account"),
        new(Id, "Web search (SearXNG)", draft.SearxngUrl.Length == 0 ? "not connected" : draft.SearxngUrl),
    ];

    private static void ClearOidc(SetupDraft draft)
    {
        draft.OidcAuthority = "";
        draft.OidcClientId = "";
        draft.OidcAdminGroup = "";
        draft.Secrets.Remove(SetupWizard.OidcClient);
    }
}
