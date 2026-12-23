namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// Every service of the "Connect more services?" step, in the order of the list. A new service is one class added here; the
/// answers it takes, its secrets and the config keys it covers follow from its declaration.
/// </summary>
internal static class SetupServices
{
    public static IReadOnlyList<ISetupService> All { get; } =
    [
        new PrintersService(),
        new SearxngService(),
        new FreshRssService(),
        new CalDavService(),
        new NotesService(),
        new SeerrService(),
        new SonarrService(),
        new RadarrService(),
        new JellyfinService(),
        new GitHubService(),
        new ProxmoxService(),
        new SsoService(),
        new McpServerService(),
        new PluginQuickstartService(),
        .. LaterService.All,
    ];

    /// <summary>The services of the list that apply to the answers so far.</summary>
    public static IEnumerable<ISetupService> Offered(SetupDraft draft) => All.Where(service => service.Applies(draft));

    /// <summary>The services the operator ticked (and that still apply).</summary>
    public static IEnumerable<ISetupService> Selected(SetupDraft draft) => Offered(draft).Where(service => draft.Services.Contains(service.Id));

    /// <summary>The ids of the questions of every service: the options of <c>--non-interactive</c>.</summary>
    public static IEnumerable<string> AnswerIds => All.SelectMany(service => service.Questions).Where(question => question.Kind != ServiceQuestionKind.Secret).Select(question => question.Id).Distinct(StringComparer.Ordinal);

    /// <summary>The secrets with a fixed name, and the prefix of those named after an item.</summary>
    public static IEnumerable<ServiceQuestion> SecretQuestions => All.SelectMany(service => service.Questions).Where(question => question.Kind == ServiceQuestionKind.Secret);

    /// <summary>Everything left to do after the installer: the services set up later and the steps a service needs.</summary>
    public static IReadOnlyList<string> StillToDo(SetupDraft draft) =>
        [.. Selected(draft).SelectMany(service => service.Later ? [$"{service.Name}: {service.DocsUrl}"] : service.StillToDo(draft))];

    /// <summary>Removes the answers and secrets of a service from the draft.</summary>
    public static void Clear(SetupDraft draft, ISetupService service)
    {
        draft.Services.Remove(service.Id);
        if (!draft.ServiceData.Remove(service.Id, out ServiceAnswers? data))
            return;

        foreach (string name in Names(data))
            draft.Secrets.Remove(name);
    }

    private static IEnumerable<string> Names(ServiceAnswers data) => data.SecretNames.Concat(data.Items.SelectMany(Names));
}
