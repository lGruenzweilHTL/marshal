using Marshal.Core.Configuration.Editing;
using Marshal.Integrations.FreshRss;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>FreshRSS through its Google Reader API. The test logs in with the API password, like the running instance.</summary>
internal sealed class FreshRssService : ISetupService
{
    public const string PasswordSecret = "freshrss_api";

    public string Id => "freshrss";

    public string Name => "RSS (FreshRSS)";

    public string DocsUrl => Docs.Page("guides/integrations/rss-freshrss");

    public IReadOnlyList<string> ConfigKeys => ["freshrss"];

    public bool Later => false;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("freshrssUrl", "FreshRSS URL") { Kind = ServiceQuestionKind.Url, Required = true, Hint = "for example http://freshrss.lan" },
        new("freshrssUser", "FreshRSS user name") { Required = true },
        new("freshrss_api", "API password") { Kind = ServiceQuestionKind.Secret, SecretBase = PasswordSecret, Required = true },
    ];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft)
    {
        ServiceAnswers a = draft.Data(Id);
        return
        [
            new YamlSetOperation("freshrss.url", a.Get("freshrssUrl")),
            new YamlSetOperation("freshrss.userName", a.Get("freshrssUser")),
            new YamlSetOperation("freshrss.apiPasswordSecret", PasswordSecret),
        ];
    }

    public async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        var options = new FreshRssOptions
        {
            Url = new Uri(answers.Get("freshrssUrl")),
            UserName = answers.Get("freshrssUser"),
            ApiPassword = draft.Secrets.GetValueOrDefault(PasswordSecret, ""),
        };
        using var client = new FreshRssClient(ServiceClients.Factory(http), Options.Create(options));
        return ServiceClients.From(await client.ListCategoriesAsync(cancellationToken), "FreshRSS");
    }

    public string Summary(SetupDraft draft) => $"{draft.Data(Id).Get("freshrssUrl")} as {draft.Data(Id).Get("freshrssUser")}";
}
