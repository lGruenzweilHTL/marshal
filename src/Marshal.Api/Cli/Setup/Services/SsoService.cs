using System.Text.Json;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// Single sign-on through OpenID Connect, next to the local login. Offered only with a domain or a proxy: the identity provider
/// redirects the browser to the public address. Shows the exact redirect address (<c>/signin-oidc/oidc</c> below the public
/// URL, see <c>AuthServiceCollectionExtensions</c>) and checks that the issuer answers with a discovery document.
/// </summary>
internal sealed class SsoService : ISetupService
{
    /// <summary>The name of the provider in <c>auth.providers</c>; the redirect address ends with it.</summary>
    public const string ProviderName = "oidc";

    public const string ClientSecret = "oidc_client";

    public string Id => "sso";

    public string Name => "Single sign-on (OpenID Connect)";

    public string DocsUrl => Docs.Page("guides/authentication/oidc");

    public IReadOnlyList<string> ConfigKeys => ["auth"];

    public bool Later => false;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("oidcAuthority", "OpenID Connect issuer URL")
        {
            Kind = ServiceQuestionKind.Url,
            Required = true,
            Hint = "for example https://auth.example.com/application/o/marshal/",
        },
        new("oidcClientId", "Client id") { Default = "marshal", Required = true },
        new("oidc_client", "Client secret") { Kind = ServiceQuestionKind.Secret, SecretBase = ClientSecret, Required = true },
        new("oidcAdminGroup", "Group whose members are administrators") { Default = "marshal-admins", Required = true },
    ];

    // The identity provider sends the browser to the public address: a LAN-only install has none.
    public bool Applies(SetupDraft draft) => draft.Reach != "lan";

    /// <summary>The address to register at the identity provider.</summary>
    public static string RedirectAddress(SetupDraft draft) => $"{draft.PublicUrl}signin-oidc/{ProviderName}";

    public string? Intro(SetupDraft draft) =>
        $"Register this redirect address at your identity provider: {RedirectAddress(draft)}. Single sign-on is added next to the local login. "
        + "The first single sign-on login claims the owner account, without a setup code: the identity provider has already checked that user and the group.";

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft)
    {
        ServiceAnswers a = draft.Data(Id);
        return
        [
            new YamlAppendOperation("auth.providers", new Dictionary<string, object?>
            {
                ["name"] = ProviderName,
                ["type"] = "oidc",
                ["displayName"] = "Single sign-on",
                ["authority"] = a.Get("oidcAuthority"),
                ["clientId"] = a.Get("oidcClientId"),
                ["clientCredentialSecret"] = ClientSecret,
                ["roleMappings"] = new Dictionary<string, object?> { [a.Get("oidcAdminGroup")] = "admin" },
            }),
        ];
    }

    public async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        string authority = answers.Get("oidcAuthority");
        var discovery = new Uri(authority.TrimEnd('/') + "/.well-known/openid-configuration");
        HttpReply reply;
        try
        {
            reply = await http.GetAsync(discovery, null, cancellationToken);
        }
        catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return Warn($"The issuer at {discovery.Host} did not answer. Check the address and that Marshal's host can reach it.");
        }

        if (reply.Status is < 200 or >= 300 || reply.Body is not { ValueKind: JsonValueKind.Object } body)
            return Warn("The issuer has no OpenID Connect discovery document at /.well-known/openid-configuration. Check the issuer URL (authentik: the address ends with /application/o/<application>/).");

        string? issuer = body.TryGetProperty("issuer", out JsonElement value) ? value.GetString() : null;
        if (issuer is null || issuer.TrimEnd('/') != authority.TrimEnd('/'))
            return Warn("The issuer names itself differently from the address you entered; login fails when they differ. Use the issuer exactly as the provider's discovery document gives it.");

        return new ProbeResult(ProbeStatus.Ok);
    }

    public bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        foreach (ConfigDocument provider in config.Items("auth.providers").Where(provider => provider.Text("name") == ProviderName))
        {
            ServiceAnswers data = draft.Data(Id);
            data.Set("oidcAuthority", provider.Text("authority"));
            data.Set("oidcClientId", provider.Text("clientId"));
            data.Set("oidcAdminGroup", provider.Entries("roleMappings").FirstOrDefault(role => role.Value.Text("") == "admin").Key ?? "");
            ServiceInput.UseSecret(draft, data, provider.Text("clientCredentialSecret"));
            return true;
        }

        return false;
    }

    public string Summary(SetupDraft draft) => $"single sign-on at {draft.Data(Id).Get("oidcAuthority")}, next to the local login";

    public IEnumerable<string> StillToDo(SetupDraft draft) =>
    [
        $"Single sign-on: register the redirect address {RedirectAddress(draft)} at your identity provider and put the administrators in the group '{draft.Data(Id).Get("oidcAdminGroup")}'. The first single sign-on login claims the owner account.",
    ];

    private static ProbeResult Warn(string message) => new(ProbeStatus.Warning, message);
}
