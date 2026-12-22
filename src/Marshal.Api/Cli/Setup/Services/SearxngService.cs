using System.Text.Json;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// Web search through the operator's own SearXNG. Marshal asks for JSON results (<c>format=json</c>); SearXNG answers 403 until
/// <c>search.formats</c> in its <c>settings.yml</c> lists <c>json</c>, which is the most common mistake, so the test names it.
/// </summary>
internal sealed class SearxngService : ISetupService
{
    public const string AuthSecret = "searxng_auth";

    public string Id => "searxng";

    public string Name => "Web search (SearXNG)";

    public string DocsUrl => Docs.Page("guides/integrations/web-search");

    public IReadOnlyList<string> ConfigKeys => ["web"];

    public bool Later => false;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("searxngUrl", "SearXNG URL") { Kind = ServiceQuestionKind.Url, Required = true, Hint = "for example http://searxng.lan:8080; keep it on the LAN or a VPN" },
        new("searxng_auth", "Authorization header value (a reverse proxy in front of SearXNG)") { Kind = ServiceQuestionKind.Secret, SecretBase = AuthSecret },
    ];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft)
    {
        List<YamlPatchOperation> operations = [new YamlSetOperation("web.searxng.url", draft.Data(Id).Get("searxngUrl"))];
        if (draft.Secrets.ContainsKey(AuthSecret))
            operations.Add(new YamlSetOperation("web.searxng.authHeaderSecret", AuthSecret));
        return operations;
    }

    public async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        var uri = new Uri(answers.Get("searxngUrl").TrimEnd('/') + "/search?q=marshal&format=json");
        string header = draft.Secrets.GetValueOrDefault(AuthSecret, "");
        HttpReply reply;
        try
        {
            reply = await http.GetAsync(uri, request =>
            {
                if (header.Length > 0)
                    request.Headers.TryAddWithoutValidation("Authorization", header);
            }, cancellationToken);
        }
        catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            string hint = uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? " Containers cannot resolve .local names: use the IP address." : "";
            return Warn($"SearXNG at {uri.Host} did not answer. Check the address and that it is running.{hint}");
        }

        switch (reply.Status)
        {
            case 403:
                return Warn("SearXNG refuses JSON results. In its settings.yml add json to search.formats (formats: [html, json] under search:) and restart it; Marshal reads the JSON format.");
            case 401:
                return Warn("The server refused the Authorization header. Check the value you entered, or leave it empty if SearXNG needs none.");
            case 404:
                return Warn("Nothing answers at /search on that address. Check the address and the path of SearXNG.");
            case >= 200 and < 300 when reply.Body is { ValueKind: JsonValueKind.Object } body && body.TryGetProperty("results", out _):
                return new ProbeResult(ProbeStatus.Ok);
            case >= 200 and < 300:
                return Warn("The address answers, but not with SearXNG's JSON results. Check the address; if it is SearXNG, add json to search.formats in its settings.yml.");
            default:
                return Warn($"SearXNG answered with status {reply.Status}. Check the address.");
        }
    }

    public IReadOnlyList<string> OwnedPaths => ["web.searxng"];

    public bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        if (!config.Has("web.searxng.url"))
            return false;

        ServiceAnswers data = draft.Data(Id);
        data.Set("searxngUrl", config.Text("web.searxng.url"));
        ServiceInput.UseSecret(draft, data, config.Text("web.searxng.authHeaderSecret"));
        return true;
    }

    public string Summary(SetupDraft draft) => draft.Data(Id).Get("searxngUrl");

    private static ProbeResult Warn(string message) => new(ProbeStatus.Warning, message);
}
