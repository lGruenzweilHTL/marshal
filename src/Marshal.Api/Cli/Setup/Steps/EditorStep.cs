using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>
/// Whether admins may change the configuration in the web UI. Yes mounts <c>config/</c> writable and gives it to the host user's group
/// (group write, setgid), the host user's group, which Marshal gets as an added group; no mounts it read-only. Most integrations the installer leaves out are set up in that editor.
/// </summary>
internal sealed class EditorStep(HostFacts host) : ISetupStep
{
    public string Id => "editor";

    public bool AppliesTo(SetupDraft draft) => true;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) => SetupFlow.Run(
        fromEnd,
        () =>
        {
            draft.HostGid = host.Gid is > 0 ? host.Gid.Value : draft.HostGid;
            return SetupPart.Skip;
        },
        () => SetupFlow.Confirm(prompter, "configEditor", "Let admins change the configuration in the web UI?", draft.ConfigEditor, value => draft.ConfigEditor = value));

    public void Clear(SetupDraft draft)
    {
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft) =>
        [new(Id, "Config editor in the web UI", draft.ConfigEditor ? "yes" : "no")];
}
