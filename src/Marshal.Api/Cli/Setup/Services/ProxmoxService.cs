using System.Net;
using System.Text.RegularExpressions;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// Read-only Proxmox VE access for the infrastructure tools. The test asks for the version with the API token; with a pinned
/// certificate fingerprint (the node's own self-signed certificate) the connection trusts exactly that certificate.
/// </summary>
internal sealed partial class ProxmoxService : ISetupService
{
    public const string TokenSecret = "proxmox_token";

    public string Id => "proxmox";

    public string Name => "Proxmox VE (read only)";

    public string DocsUrl => Docs.Page("guides/integrations/proxmox");

    public IReadOnlyList<string> ConfigKeys => ["proxmox"];

    public bool Later => false;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("proxmoxUrl", "Proxmox address") { Kind = ServiceQuestionKind.Url, Required = true, Hint = "for example https://pve.lan:8006/", Validate = ServiceInput.Https },
        new("proxmoxTokenId", "API token id")
        {
            Required = true,
            Hint = "user@realm!name, for example marshal@pve!marshal; give the token only the PVEAuditor role on /",
            Validate = value => TokenId().IsMatch(value) ? null : "A token id looks like user@realm!name.",
        },
        new("proxmox_token", "API token secret (a UUID)") { Kind = ServiceQuestionKind.Secret, SecretBase = TokenSecret, Required = true },
        new("proxmoxFingerprint", "SHA-256 fingerprint of the node's certificate (needed for the self-signed one)")
        {
            Hint = "Node, System, Certificates; empty if the certificate is trusted",
            Validate = ServiceInput.Fingerprint,
        },
    ];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft)
    {
        ServiceAnswers a = draft.Data(Id);
        List<YamlPatchOperation> operations =
        [
            new YamlSetOperation("proxmox.url", a.Get("proxmoxUrl")),
            new YamlSetOperation("proxmox.tokenId", a.Get("proxmoxTokenId")),
            new YamlSetOperation("proxmox.tokenSecret", TokenSecret),
        ];
        if (a.Get("proxmoxFingerprint").Length > 0)
            operations.Add(new YamlSetOperation("proxmox.certificateFingerprint", ServiceInput.WithColons(a.Get("proxmoxFingerprint"))));
        return operations;
    }

    public async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        var uri = new Uri(answers.Get("proxmoxUrl").TrimEnd('/') + "/api2/json/version");
        string token = $"PVEAPIToken={answers.Get("proxmoxTokenId")}={draft.Secrets.GetValueOrDefault(TokenSecret, "")}";
        string fingerprint = ServiceInput.Normalize(answers.Get("proxmoxFingerprint")) ?? "";
        SetupHttp client = fingerprint.Length > 0 ? http.Pinned(fingerprint) : http;
        try
        {
            HttpReply reply = await client.GetAsync(uri, request => request.Headers.TryAddWithoutValidation("Authorization", token), cancellationToken);
            return reply.Status switch
            {
                >= 200 and < 300 => new ProbeResult(ProbeStatus.Ok),
                (int)HttpStatusCode.Unauthorized or (int)HttpStatusCode.Forbidden => Warn("Proxmox refused the token. Check the token id and secret, and that privilege separation is on with the PVEAuditor role on /."),
                _ => Warn($"Proxmox answered with status {reply.Status}. Check the address (the API port is 8006)."),
            };
        }
        catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            string hint = fingerprint.Length == 0 ? " A self-signed certificate needs its SHA-256 fingerprint: enter it in the last question." : " Check the fingerprint against the node's certificate.";
            return Warn($"Proxmox at {uri.Host} could not be reached or its certificate is not trusted.{hint}");
        }
    }

    public IReadOnlyList<string> OwnedPaths => ["proxmox"];

    public bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        if (!config.Has("proxmox.url"))
            return false;

        ServiceAnswers data = draft.Data(Id);
        data.Set("proxmoxUrl", config.Text("proxmox.url"));
        data.Set("proxmoxTokenId", config.Text("proxmox.tokenId"));
        data.Set("proxmoxFingerprint", config.Text("proxmox.certificateFingerprint"));
        ServiceInput.UseSecret(draft, data, config.Text("proxmox.tokenSecret"));
        return true;
    }

    public string Summary(SetupDraft draft) => $"{draft.Data(Id).Get("proxmoxUrl")} as {draft.Data(Id).Get("proxmoxTokenId")}";

    private static ProbeResult Warn(string message) => new(ProbeStatus.Warning, message);

    [GeneratedRegex(@"^[^@\s]+@[^!\s]+![A-Za-z0-9_.-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex TokenId();
}
