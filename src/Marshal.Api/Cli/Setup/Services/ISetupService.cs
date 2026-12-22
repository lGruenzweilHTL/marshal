using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// One service Marshal can connect, as one class: its questions as data, what they write into <c>marshal.yaml</c> (and other
/// files), and the test of the answers. The "Connect more services?" step lists every service; a service that can only be
/// connected later (<see cref="Later"/>) asks nothing and is shown again at the end with its link.
/// </summary>
internal interface ISetupService
{
    /// <summary>Stable name; the value of the choice in the <c>services</c> answer.</summary>
    string Id { get; }

    /// <summary>What the operator sees in the list.</summary>
    string Name { get; }

    /// <summary>The documentation page that explains the service (and the steps that only work later).</summary>
    string DocsUrl { get; }

    /// <summary>The top-level keys of <c>marshal.yaml</c> (or the files) this service is configured by; compared with the config schema in a test.</summary>
    IReadOnlyList<string> ConfigKeys { get; }

    /// <summary>True for a service that needs a login or a device that exists only later: nothing is asked.</summary>
    bool Later { get; }

    /// <summary>Why it is set up later (shown in the list).</summary>
    string LaterReason => "";

    /// <summary>The ids of services this one cannot work without (Sonarr needs Seerr): they are ticked with it.</summary>
    IReadOnlyList<string> Requires => [];

    /// <summary>False when the answers so far make the service meaningless (single sign-on without a domain or proxy).</summary>
    bool Applies(SetupDraft draft) => true;

    /// <summary>A note shown before the questions, or null.</summary>
    string? Intro(SetupDraft draft) => null;

    /// <summary>The questions, asked in order (once per item for a service with <see cref="Repeats"/>).</summary>
    IReadOnlyList<ServiceQuestion> Questions { get; }

    /// <summary>True when the operator can add the service more than once (printers, CalDAV accounts, repositories, MCP servers).</summary>
    bool Repeats => false;

    /// <summary>
    /// Fills the answers of this service from the files of an existing install (so running the installer again offers them as
    /// defaults). False when the service is not set up there. Secret values are already in <see cref="SetupDraft.Secrets"/>.
    /// </summary>
    bool Read(ConfigDocument config, string root, SetupDraft draft) => false;

    /// <summary>
    /// The dotted paths of <c>marshal.yaml</c> only this service owns: when the operator unticks a service that is set up, they are
    /// removed. Empty for a service that lives in other files (an MCP server, a plugin) or shares its keys.
    /// </summary>
    IReadOnlyList<string> OwnedPaths => [];

    /// <summary>The changes to <c>config/marshal.yaml</c>.</summary>
    IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft);

    /// <summary>Other files below <c>config/</c> (the file of an MCP server, the plugin quickstart); <paramref name="templates"/> is the folder of the templates embedded in the image.</summary>
    IReadOnlyList<ServiceFile> Files(SetupDraft draft, string templates) => [];

    /// <summary>Tests one set of answers (one item for a repeating service) with the address the running instance will use.</summary>
    Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken) =>
        Task.FromResult(new ProbeResult(ProbeStatus.NotTestable));

    /// <summary>The line of the review: what was set up, without secret values.</summary>
    string Summary(SetupDraft draft);

    /// <summary>What is left to do after the installer, for the end of the setup.</summary>
    IEnumerable<string> StillToDo(SetupDraft draft) => [];
}
