using System.Net;
using System.Text.RegularExpressions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// CalDAV calendars (Nextcloud, Radicale, Baikal, Fastmail, iCloud), one account per item. The test asks the server for the
/// properties of the address (PROPFIND, depth 0) with the account's credentials; calendars are discovered when Marshal starts.
/// </summary>
internal sealed partial class CalDavService : ISetupService
{
    public string Id => "caldav";

    public string Name => "Calendars (CalDAV)";

    public string DocsUrl => Docs.Page("guides/integrations/calendar");

    public IReadOnlyList<string> ConfigKeys => ["calendar"];

    public bool Later => false;

    public bool Repeats => true;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("caldavAccount", "Account name")
        {
            Required = true,
            Default = "nextcloud",
            Hint = "lowercase letters, digits and _; calendars appear as caldav:<name>/<calendar>",
            Validate = value => AccountId().IsMatch(value) ? null : "An account name starts with a lowercase letter and has lowercase letters, digits or _.",
            ValidateAmong = (value, others) => ServiceInput.Unique(value, others, "caldavAccount", "CalDAV account"),
        },
        new("caldavUrl", "CalDAV address") { Kind = ServiceQuestionKind.Url, Required = true, Hint = "for example https://cloud.example.org/remote.php/dav/", Validate = ServiceInput.HttpsOrLocalHttp },
        new("caldavUser", "User name") { Required = true },
        new("caldav_password", "Password (an app password where the server offers one)") { Kind = ServiceQuestionKind.Secret, SecretBase = "caldav_", SecretSuffixKey = "caldavAccount", Required = true },
    ];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft) =>
    [
        new YamlSetOperation("calendar.caldav.accounts", draft.Data(Id).Items.ToDictionary(
            item => item.Get("caldavAccount"),
            item => (object?)new Dictionary<string, object?>
            {
                ["url"] = item.Get("caldavUrl"),
                ["username"] = item.Get("caldavUser"),
                ["passwordSecret"] = SecretOf(item),
            })),
    ];

    public async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        var uri = new Uri(answers.Get("caldavUrl"));
        string password = draft.Secrets.GetValueOrDefault(SecretOf(answers), "");
        string login = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{answers.Get("caldavUser")}:{password}"));
        HttpReply reply;
        try
        {
            reply = await http.SendAsync(new HttpMethod("PROPFIND"), uri, request =>
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Basic " + login);
                request.Headers.TryAddWithoutValidation("Depth", "0");
            }, cancellationToken);
        }
        catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return Warn($"The CalDAV server at {uri.Host} did not answer. Check the address and that it is running.");
        }

        return reply.Status switch
        {
            207 or (>= 200 and < 300) => new ProbeResult(ProbeStatus.Ok),
            (int)HttpStatusCode.Unauthorized or (int)HttpStatusCode.Forbidden => Warn("The server refused the user name or password. Use an app password where the server offers one."),
            (int)HttpStatusCode.NotFound => Warn("Nothing answers at that address. Nextcloud ends with /remote.php/dav/, Fastmail with /dav/."),
            _ => Warn($"The server answered with status {reply.Status}. Check the address."),
        };
    }

    public IReadOnlyList<string> OwnedPaths => ["calendar.caldav"];

    public bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        ServiceAnswers data = draft.Data(Id);
        foreach ((string account, ConfigDocument settings) in config.Entries("calendar.caldav.accounts"))
        {
            var item = new ServiceAnswers();
            item.Set("caldavAccount", account);
            item.Set("caldavUrl", settings.Text("url"));
            item.Set("caldavUser", settings.Text("username"));
            ServiceInput.UseSecret(draft, item, settings.Text("passwordSecret"));
            data.Items.Add(item);
        }

        return data.Items.Count > 0;
    }

    public string Summary(SetupDraft draft) => string.Join(", ", draft.Data(Id).Items.Select(item => item.Get("caldavAccount")));

    private static string SecretOf(ServiceAnswers item) => new ServiceQuestion("", "") { SecretBase = "caldav_", SecretSuffixKey = "caldavAccount" }.SecretName(item);

    private static ProbeResult Warn(string message) => new(ProbeStatus.Warning, message);

    [GeneratedRegex("^[a-z][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex AccountId();
}
