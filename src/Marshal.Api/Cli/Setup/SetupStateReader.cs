using System.Net;
using System.Text.RegularExpressions;
using Marshal.Abstractions;
using Marshal.Api.Cli.Setup.Services;

namespace Marshal.Api.Cli.Setup;

/// <summary>What <see cref="SetupStateReader"/> found in an install folder.</summary>
/// <param name="Draft">The answers that would produce this install.</param>
/// <param name="ComposeText">The <c>compose.yaml</c> on disk.</param>
/// <param name="ImageTag">The version in the image line of the Marshal service (<c>update.sh</c> changes it).</param>
/// <param name="WrittenBy">The version in the header comment of <c>compose.yaml</c>: the version of the installer that wrote the layout.
/// It is the image tag when the file has no header.</param>
internal sealed record ExistingInstall(SetupDraft Draft, string ComposeText, string ImageTag, string WrittenBy);

/// <summary>
/// Turns the files of an install (<c>compose.yaml</c>, <c>config/marshal.yaml</c>, the Caddyfile, <c>config/mcp/</c> and the names
/// and contents of <c>secrets/</c>) back into a <see cref="SetupDraft"/>, so running <c>marshal init</c> again offers the current
/// values as defaults. Secret values are loaded only so that they are kept and can be tested; the wizard never shows them.
/// What the files cannot tell (the fixed address of a proxy that is not ours, for example) stays empty and is asked again.
/// </summary>
internal static partial class SetupStateReader
{
    /// <summary>True when <paramref name="root"/> holds a <c>compose.yaml</c> of Marshal and a <c>config/marshal.yaml</c>.</summary>
    public static bool IsInstall(string root) =>
        File.Exists(Path.Combine(root, "compose.yaml")) && File.Exists(Path.Combine(root, "config", "marshal.yaml"));

    public static Result<ExistingInstall> Read(string root)
    {
        string composeText = File.ReadAllText(Path.Combine(root, "compose.yaml"));
        Match image = ImageLine().Match(composeText);
        if (!image.Success)
            return new Error("setup.not_marshal", "compose.yaml is not the one of a Marshal install (its image is not ghcr.io/lgruenzweilhtl/marshal).", ErrorType.Validation);

        var compose = ConfigDocument.Parse(composeText);
        var config = ConfigDocument.Parse(File.ReadAllText(Path.Combine(root, "config", "marshal.yaml")));
        if (compose is null || config is null)
            return new Error("setup.unreadable", "compose.yaml or config/marshal.yaml is not valid YAML; fix it, then run the installer again.", ErrorType.Validation);

        var draft = new SetupDraft { FromInstall = true };
        ReadCompose(compose, composeText, draft);
        ReadSecrets(root, compose, draft);
        ReadModels(config, draft);
        ReadReach(root, compose, config, draft);
        ReadMain(config, draft);

        foreach (ISetupService service in SetupServices.All.Where(service => !service.Later))
        {
            if (service.Read(config, root, draft))
                draft.Services.Add(service.Id);
            else
                draft.ServiceData.Remove(service.Id);
        }

        Match header = WrittenByLine().Match(composeText);
        return new ExistingInstall(draft, composeText, image.Groups[1].Value, header.Success ? header.Groups[1].Value : image.Groups[1].Value);
    }

    // The secrets of the Marshal service in compose.yaml (a stale file in secrets/ is not one of them), with their values.
    private static void ReadSecrets(string root, ConfigDocument compose, SetupDraft draft)
    {
        foreach (string name in compose.List("services.marshal.secrets"))
        {
            string path = Path.Combine(root, "secrets", name);
            if (File.Exists(path))
                draft.Secrets[name] = File.ReadAllText(path).TrimEnd('\r', '\n');
        }
    }

    private static void ReadModels(ConfigDocument config, SetupDraft draft)
    {
        draft.Provider = Or(config.Text("models.standard.provider"), "ollama");
        draft.ModelEndpoint = config.Text("models.standard.endpoint");
        draft.FastModel = config.Text("models.fast.model");
        draft.StandardModel = config.Text("models.standard.model");
        draft.EmbeddingProvider = Or(config.Text("embedding.provider"), "ollama");
        draft.EmbeddingEndpoint = config.Text("embedding.endpoint");
        draft.EmbeddingModel = config.Text("embedding.model");

        string chatKey = config.Text("models.standard.apiKeySecret");
        draft.EmbeddingUsesChatKey = chatKey.Length > 0 && config.Text("embedding.apiKeySecret") == chatKey;
        draft.EmbeddingSource = draft.EmbeddingEndpoint == draft.ModelEndpoint && draft.Provider != "anthropic"
            ? "same"
            : ComposeRenderer.IsOllamaService(draft.EmbeddingEndpoint) ? "bundled" : "other";
    }

    private static void ReadMain(ConfigDocument config, SetupDraft draft)
    {
        draft.Language = Or(config.Text("owner.language"), "en");
        draft.HaUrl = config.Text("ha.url");
        draft.InstalledTimeZone = config.Text("instance.timeZone");
        draft.PublicUrl = config.Text("notifications.publicUrl");
        draft.Demo = config.Flag("demo.enabled");
        foreach (ConfigDocument provider in config.Items("auth.providers").Where(provider => provider.Text("name") == "local"))
            draft.ServerDomain = provider.Text("serverDomain");
        draft.PathBase = config.Text("http.pathBase");
    }

    private static void ReadCompose(ConfigDocument compose, string composeText, SetupDraft draft)
    {
        foreach (string port in compose.List("services.marshal.ports"))
        {
            string[] parts = port.Split(':');
            if (parts.Length >= 2 && int.TryParse(parts[^2], out int host) && int.TryParse(parts[^1], out int container))
            {
                if (container == ComposeRenderer.ContainerHttpPort)
                    draft.HttpPort = host;
                else if (container == ComposeRenderer.ContainerHttpsPort)
                    (draft.HttpsPort, draft.LocalCertificate) = (host, true);
            }
        }

        draft.ConfigEditor = compose.List("services.marshal.volumes").Any(volume => volume.StartsWith("./config:/config", StringComparison.Ordinal) && volume.EndsWith(":rw", StringComparison.Ordinal));
        draft.HostGid = compose.List("services.marshal.group_add").Select(group => int.TryParse(group, out int gid) ? gid : 0).FirstOrDefault();
        if (draft.HostGid == 0 && !draft.ConfigEditor && ReadOnlyGroup().Match(composeText) is { Success: true } comment && int.TryParse(comment.Groups[1].Value, out int commented) && commented != ImageUser.Fallback.Gid)
            draft.HostGid = commented;
        draft.OllamaGpu = compose.Has("services.ollama.deploy.resources.reservations.devices");
        foreach ((string name, ConfigDocument network) in compose.Entries("networks"))
        {
            if (name == "default")
                draft.PinnedSubnet = network.Items("ipam.config").Select(entry => entry.Text("subnet")).FirstOrDefault() ?? "";
            else if (network.Flag("external"))
                draft.ExternalNetwork = Or(network.Text("name"), name);
        }

        draft.CaddyAddress = compose.Text("services.caddy.networks.default.ipv4_address");
    }

    // How Marshal is reached, as the answers of the reach step that lead to these files.
    private static void ReadReach(string root, ConfigDocument compose, ConfigDocument config, SetupDraft draft)
    {
        draft.TrustedProxies = [.. config.List("http.trustedProxies")];

        // The caddy service decides: a Caddyfile left behind after the domain was given up is not used.
        if (compose.Has("services.caddy"))
        {
            string caddyDomain = ReadCaddyDomain(root);
            if (caddyDomain.Length == 0 && Uri.TryCreate(config.Text("notifications.publicUrl"), UriKind.Absolute, out Uri? publicUrl))
                caddyDomain = publicUrl.Host;
            if (caddyDomain.Length > 0)
            {
                (draft.Reach, draft.CaddyDomain, draft.PublicDomain) = ("domain", caddyDomain, caddyDomain);
                return;
            }
        }

        if (draft.LocalCertificate || config.Flag("http.localCertificate.enabled"))
        {
            draft.Reach = "lan";
            draft.LocalNames = [.. config.List("http.localCertificate.names")];
            draft.HostAddress = draft.LocalNames.FirstOrDefault(name => IPAddress.TryParse(name, out _)) ?? "";
            return;
        }

        draft.Reach = draft.TrustedProxies.Count > 0 || config.Has("notifications.publicUrl") ? "proxy" : "lan";
        draft.PublicDomain = config.Text("notifications.publicUrl");
        if (draft.ExternalNetwork.Length > 0)
        {
            (draft.ProxyLocation, draft.ProxyNetwork) = ("container", draft.ExternalNetwork);
            draft.ProxySubnet = draft.TrustedProxies.Count > 0 ? draft.TrustedProxies[0] : "";
            return;
        }

        bool onThisHost = draft.PinnedSubnet.Length > 0 && draft.TrustedProxies.SequenceEqual([HostFacts.Gateway(draft.PinnedSubnet)]);
        draft.ProxyLocation = onThisHost ? "host" : "machine";
        draft.ProxyAddress = onThisHost ? "" : string.Join(",", draft.TrustedProxies);
    }

    private static string ReadCaddyDomain(string root)
    {
        string path = Path.Combine(root, ComposeRenderer.CaddyfilePath);
        if (!File.Exists(path))
            return "";

        foreach (string line in File.ReadLines(path))
        {
            Match site = CaddySite().Match(line);
            if (site.Success)
                return site.Groups[1].Value;
        }

        return "";
    }

    private static string Or(string value, string fallback) => value.Length > 0 ? value : fallback;

    [GeneratedRegex(@"^\s+image:\s*ghcr\.io/lgruenzweilhtl/marshal:(\S+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ImageLine();

    // The recipe in the comment of a read-only config volume names the group the folder belongs to.
    [GeneratedRegex(@"chown -R :(\d+) config", RegexOptions.CultureInvariant)]
    private static partial Regex ReadOnlyGroup();

    [GeneratedRegex(@"^# Written by `marshal init` for Marshal (\S+)\. ", RegexOptions.CultureInvariant)]
    private static partial Regex WrittenByLine();

    [GeneratedRegex(@"^([A-Za-z0-9.-]+)\s*\{\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex CaddySite();
}
