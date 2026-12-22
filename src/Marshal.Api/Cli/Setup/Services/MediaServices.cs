using Marshal.Core.Configuration.Editing;
using Marshal.Integrations.Media;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>The media tools need Seerr; Sonarr, Radarr and Jellyfin only add to it.</summary>
internal abstract class MediaService : ISetupService
{
    protected const string MediaDocs = "guides/integrations/media";

    public abstract string Id { get; }

    public abstract string Name { get; }

    public string DocsUrl => Docs.Page(MediaDocs);

    public IReadOnlyList<string> ConfigKeys => ["media"];

    public bool Later => false;

    public abstract IReadOnlyList<ServiceQuestion> Questions { get; }

    public virtual IReadOnlyList<string> Requires => [];

    public abstract IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft);

    public abstract IReadOnlyList<string> OwnedPaths { get; }

    public virtual bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        string url = config.Text($"media.{Id}.url");
        if (url.Length == 0)
            return false;

        draft.Data(Id).Set(UrlKey, url);
        ServiceInput.UseSecret(draft, draft.Data(Id), config.Text($"media.{Id}.apiKeySecret"));
        return true;
    }

    public abstract Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken);

    public string Summary(SetupDraft draft) => draft.Data(Id).Get(UrlKey);

    protected abstract string UrlKey { get; }

    protected static ServiceQuestion UrlQuestion(string id, string text, string hint) =>
        new(id, text) { Kind = ServiceQuestionKind.Url, Required = true, Hint = hint };

    protected static ServiceQuestion KeyQuestion(string secret, string text) =>
        new(secret, text) { Kind = ServiceQuestionKind.Secret, SecretBase = secret, Required = true };

    protected static IReadOnlyList<YamlPatchOperation> Entry(string key, string url, string secret) =>
    [
        new YamlSetOperation($"media.{key}.url", url),
        new YamlSetOperation($"media.{key}.apiKeySecret", secret),
    ];
}

/// <summary>Search and request titles through Seerr. The test reads the latest requests with the client of the media tools.</summary>
internal sealed class SeerrService : MediaService
{
    public const string KeySecret = "seerr_api_key";

    public override string Id => "seerr";

    public override string Name => "Media requests (Seerr)";

    protected override string UrlKey => "seerrUrl";

    public override IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        UrlQuestion("seerrUrl", "Seerr URL", "for example https://seerr.lan/"),
        KeyQuestion(KeySecret, "Seerr API key (Settings, General)"),
    ];

    public override IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft) => Entry("seerr", draft.Data(Id).Get("seerrUrl"), KeySecret);

    public override IReadOnlyList<string> OwnedPaths => ["media.seerr"];

    public override async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        var options = new MediaOptions { Seerr = new Integrations.Media.MediaService { Url = new Uri(answers.Get("seerrUrl")), ApiKeySecret = KeySecret } };
        var client = new SeerrRestClient(ServiceClients.Factory(http), Options.Create(options), ServiceClients.Secrets(draft));
        return ServiceClients.From(await client.GetRequestsAsync(1, cancellationToken), "Seerr");
    }
}

/// <summary>Upcoming episodes and the download queue of Sonarr, read only.</summary>
internal sealed class SonarrService : ArrService
{
    public override string Id => "sonarr";

    public override string Name => "Series (Sonarr)";

    protected override ArrKind Kind => ArrKind.Sonarr;

    protected override string Secret => "sonarr_api_key";
}

/// <summary>Upcoming movies and the download queue of Radarr, read only.</summary>
internal sealed class RadarrService : ArrService
{
    public override string Id => "radarr";

    public override string Name => "Movies (Radarr)";

    protected override ArrKind Kind => ArrKind.Radarr;

    protected override string Secret => "radarr_api_key";
}

internal abstract class ArrService : MediaService
{
    protected abstract ArrKind Kind { get; }

    protected abstract string Secret { get; }

    protected override string UrlKey => Id + "Url";

    public override IReadOnlyList<string> Requires => ["seerr"];

    public override IReadOnlyList<ServiceQuestion> Questions =>
    [
        UrlQuestion(UrlKey, $"{Name} URL", $"for example https://{Id}.lan/"),
        KeyQuestion(Secret, $"{Name} API key (full access: Marshal only reads)"),
    ];

    public override IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft) => Entry(Id, draft.Data(Id).Get(UrlKey), Secret);

    public override IReadOnlyList<string> OwnedPaths => [$"media.{Id}"];

    public override async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        var service = new Integrations.Media.MediaService { Url = new Uri(answers.Get(UrlKey)), ApiKeySecret = Secret };
        var options = new MediaOptions { Sonarr = Kind == ArrKind.Sonarr ? service : null, Radarr = Kind == ArrKind.Radarr ? service : null };
        var client = new ArrRestClient(ServiceClients.Factory(http), Options.Create(options), ServiceClients.Secrets(draft));
        return ServiceClients.From(await client.GetQueueAsync(Kind, cancellationToken), Name);
    }
}

/// <summary>Links to titles in the Jellyfin web client. Marshal sends no request to Jellyfin; the test only checks that it answers.</summary>
internal sealed class JellyfinService : MediaService
{
    public override string Id => "jellyfin";

    public override string Name => "Media links (Jellyfin)";

    protected override string UrlKey => "jellyfinUrl";

    public override IReadOnlyList<string> Requires => ["seerr"];

    public override IReadOnlyList<ServiceQuestion> Questions { get; } = [UrlQuestion("jellyfinUrl", "Jellyfin URL", "for example https://jellyfin.lan/")];

    public override IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft) => [new YamlSetOperation("media.jellyfinUrl", draft.Data(Id).Get("jellyfinUrl"))];

    public override IReadOnlyList<string> OwnedPaths => ["media.jellyfinUrl"];

    public override bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        if (!config.Has("media.jellyfinUrl"))
            return false;

        draft.Data(Id).Set("jellyfinUrl", config.Text("media.jellyfinUrl"));
        return true;
    }

    public override async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        var uri = new Uri(answers.Get("jellyfinUrl").TrimEnd('/') + "/System/Info/Public");
        try
        {
            HttpReply reply = await http.GetAsync(uri, null, cancellationToken);
            return reply.Status is >= 200 and < 300
                ? new ProbeResult(ProbeStatus.Ok)
                : new ProbeResult(ProbeStatus.Warning, $"Jellyfin answered with status {reply.Status}. Check the address.");
        }
        catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new ProbeResult(ProbeStatus.Warning, $"Jellyfin at {uri.Host} did not answer. Check the address and that it is running.");
        }
    }
}
