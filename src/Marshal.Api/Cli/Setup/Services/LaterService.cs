using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// A service that is set up after the installer: it needs a login in the browser, a device that exists only later or a token that
/// Marshal creates once it runs. Nothing is asked; the list shows the reason and the link, and the end of the setup repeats it.
/// </summary>
internal sealed class LaterService(string id, string name, string docs, string reason, params string[] configKeys) : ISetupService
{
    public string Id => id;

    public string Name => name;

    public string DocsUrl => Docs.Page(docs);

    public IReadOnlyList<string> ConfigKeys => configKeys;

    public bool Later => true;

    public string LaterReason => reason;

    public IReadOnlyList<ServiceQuestion> Questions => [];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft) => [];

    public string Summary(SetupDraft draft) => "later";

    /// <summary>The services of this kind.</summary>
    public static IEnumerable<ISetupService> All =>
    [
        new LaterService("mail", "Mail accounts", "guides/integrations/mail", "you sign in at Google or Microsoft in the browser", "oauth"),
        new LaterService("music", "Music (Music Assistant)", "guides/integrations/music", "needs the Music Assistant players of Home Assistant", "music"),
        new LaterService("displays", "Screens for artifacts", "guides/displays", "needs the media players of your screens", "displays"),
        new LaterService("webhooks", "Webhooks (Uptime Kuma, Proxmox notifications, Seerr)", "guides/integrations/uptime-kuma", "needs a token that Marshal creates once it runs", "webhooks"),
        new LaterService("executors", "Coding executor", "installation/executor-host", "runs on a separate host", "executors"),
    ];
}
