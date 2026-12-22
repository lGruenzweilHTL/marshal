using System.Globalization;
using System.Net;
using Marshal.Abstractions.Setup;
using Marshal.Api.Tls;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>
/// How browsers reach Marshal. <c>lan</c>: Marshal's own certificate for the host's address and name. <c>domain</c>: the bundled
/// Caddy gets a public certificate. <c>proxy</c>: an existing reverse proxy, where it runs decides the address Marshal trusts.
/// A domain is never finished without one of the two: Caddy, or a trusted address. Everything the files need is worked out here
/// and kept in the draft.
/// </summary>
internal sealed class ReachStep(HostFacts host) : ISetupStep
{
    private const string Lan = "lan";
    private const string Domain = "domain";
    private const string Proxy = "proxy";
    private const int ContainerHttpsPort = 8443;
    private const int DefaultHttpPort = 8080;

    private static readonly SetupChoice[] _ways =
    [
        new(Lan, "Only on my network: Marshal serves HTTPS itself (certificate warning on first use)"),
        new(Domain, "Through a domain: add Caddy, which gets a public certificate"),
        new(Proxy, "Through a domain behind my existing reverse proxy"),
    ];

    private static readonly SetupChoice[] _locations =
    [
        new("host", "On this host (outside Docker)"),
        new("container", "In a Docker container on this host"),
        new("machine", "On another machine"),
    ];

    public string Id => "reach";

    public bool AppliesTo(SetupDraft draft) => true;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) => SetupFlow.Run(
        fromEnd,
        () => SetupFlow.Ask(prompter, new SetupQuestion("reach", "How do you open Marshal in a browser?") { Choices = _ways, Default = draft.Reach }, value => ChangeWay(draft, value)),
        () => draft.Reach != Lan
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("hostAddress", "LAN address of this host")
            {
                Default = draft.HostAddress.Length > 0 ? draft.HostAddress : host.Address,
                Hint = "browsers use it; the certificate covers it. Empty: only localhost and the host name",
                Validate = ValidateAddress,
            }, value => draft.HostAddress = value),
        // Asked only when 8080 is taken or in a re-run; a port given with the answers always counts.
        () => prompter is not AnswersPrompter && !draft.FromInstall && !host.UsedPorts.Contains(DefaultHttpPort) && draft.HttpPort == DefaultHttpPort
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("httpPort", "HTTP port on this host")
            {
                Default = (host.UsedPorts.Contains(draft.HttpPort) ? FreePort(DefaultHttpPort, except: draft.HttpsPort) : draft.HttpPort).ToString(CultureInfo.InvariantCulture),
                Hint = (host.UsedPorts.Contains(DefaultHttpPort) ? $"port {DefaultHttpPort} is in use on this host; " : "") + $"Home Assistant and other clients with a token reach Marshal on this port (the container's stays {DefaultHttpPort})",
                Validate = value => ValidateHttpPort(value, draft),
            }, value => draft.HttpPort = int.Parse(value, CultureInfo.InvariantCulture)),
        () => draft.Reach != Lan
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("httpsPort", "HTTPS port on this host")
            {
                Default = (host.UsedPorts.Contains(draft.HttpsPort) || draft.HttpsPort == draft.HttpPort ? FreePort(ContainerHttpsPort, except: draft.HttpPort) : draft.HttpsPort).ToString(CultureInfo.InvariantCulture),
                Hint = $"the port of the address you open; port {draft.HttpPort.ToString(CultureInfo.InvariantCulture)} stays for Home Assistant and other clients with a token",
                Validate = value => ValidatePort(value, draft),
            }, value => draft.HttpsPort = int.Parse(value, CultureInfo.InvariantCulture)),
        () => draft.Reach == Lan
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, DomainQuestion(draft), value => draft.PublicDomain = value),
        () => draft.Reach != Domain || !(host.UsedPorts.Contains(80) || host.UsedPorts.Contains(443))
            ? SetupPart.Skip
            : Ports(prompter, host),
        () => draft.Reach != Proxy
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("proxyLocation", "Where does your reverse proxy run?") { Choices = _locations, Default = draft.ProxyLocation.Length > 0 ? draft.ProxyLocation : "host" }, value => draft.ProxyLocation = value),
        () => draft.Reach != Proxy || draft.ProxyLocation != "container"
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, NetworkQuestion(draft), value => draft.ProxyNetwork = value),
        () => draft.Reach != Proxy || draft.ProxyLocation != "container" || host.Networks.Any(network => network.Name == draft.ProxyNetwork)
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("proxySubnet", "Subnet of that network") { Default = draft.ProxySubnet, Required = true, Hint = "from docker network inspect, for example 172.20.0.0/16", Validate = ValidateSubnet }, value => draft.ProxySubnet = value),
        () => draft.Reach != Proxy || draft.ProxyLocation != "machine"
            ? SetupPart.Skip
            : SetupFlow.Ask(prompter, new SetupQuestion("proxyAddress", "IP address of the proxy") { Default = draft.ProxyAddress, Required = true, Hint = "addresses or CIDR networks, comma separated; Marshal trusts only these", Validate = Validation.Proxies }, value => draft.ProxyAddress = value),
        () =>
        {
            Plan(draft, prompter);
            return SetupPart.Skip;
        });

    public void Clear(SetupDraft draft)
    {
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft)
    {
        yield return new(Id, "Opened at", draft.PublicUrl);
        yield return new(Id, "How", _ways.First(choice => choice.Value == draft.Reach).Label);
        if (draft.HttpPort != DefaultHttpPort)
            yield return new(Id, "HTTP port (clients with a token)", draft.HttpPort.ToString(CultureInfo.InvariantCulture));
        if (draft.TrustedProxies.Count > 0)
            yield return new(Id, "Trusted proxies", string.Join(", ", draft.TrustedProxies));
    }

    private static readonly int[] WebPorts = [80, 443];

    private static SetupPart Ports(ISetupPrompter prompter, HostFacts host)
    {
        string taken = string.Join(" and ", WebPorts.Where(host.UsedPorts.Contains));
        SetupWarningChoice choice = prompter.Warn("ports", $"Caddy needs ports 80 and 443 to get the certificate, but port {taken} is in use on this host. Free it, or go back and choose another way.", canRetry: false);
        return choice == SetupWarningChoice.Back ? SetupPart.Back : SetupPart.Next;
    }

    // The answers of the other ways do not belong to this one.
    private static void ChangeWay(SetupDraft draft, string way)
    {
        if (way == draft.Reach)
            return;

        draft.Reach = way;
        draft.PublicDomain = "";
        draft.ProxyLocation = "";
        draft.ProxyNetwork = "";
        draft.ProxySubnet = "";
        draft.ProxyAddress = "";
    }

    private SetupQuestion DomainQuestion(SetupDraft draft) => draft.Reach == Domain
        ? new SetupQuestion("publicDomain", "Domain of Marshal")
        {
            Default = draft.PublicDomain,
            Required = true,
            Hint = "for example marshal.example.com; its DNS record must point to this host, ports 80 and 443 must be reachable",
            Validate = Validation.Domain,
        }
        : new SetupQuestion("publicDomain", "Domain or URL of Marshal as your proxy serves it")
        {
            Default = draft.PublicDomain,
            Required = true,
            Hint = "for example marshal.example.com or https://home.example.com/marshal/",
            Validate = ValidateDomainOrUrl,
        };

    private SetupQuestion NetworkQuestion(SetupDraft draft) => new("proxyNetwork", "Docker network of the proxy")
    {
        Choices = [.. host.Networks.Select(network => new SetupChoice(network.Name, $"{network.Name} ({network.Subnet})"))],
        AllowCustom = true,
        Default = draft.ProxyNetwork.Length > 0 ? draft.ProxyNetwork : (host.Networks.Count > 0 ? host.Networks[0].Name : null) ?? "",
        Required = true,
        Hint = "Marshal joins this network, so the proxy reaches it as marshal:8080",
        Validate = value => value.Contains(' ', StringComparison.Ordinal) ? "A network name has no spaces." : null,
    };

    private string? ValidateAddress(string value) =>
        IPAddress.TryParse(value, out IPAddress? address) && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            ? null
            : $"{value} is not an IPv4 address such as 192.168.1.20.";

    private string? ValidatePort(string value, SetupDraft draft)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
            return "Enter a port number from 1 to 65535.";
        if (port == draft.HttpPort)
            return $"Port {port} is Marshal's plain HTTP port; choose another one for HTTPS.";
        return host.UsedPorts.Contains(port) ? $"Port {port} is in use on this host (checked by the installer). Choose another one." : null;
    }

    private string? ValidateHttpPort(string value, SetupDraft draft)
    {
        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
            return "Enter a port number from 1 to 65535.";
        if (host.UsedPorts.Contains(port))
            return $"Port {port} is in use on this host (checked by the installer). Choose another one.";
        if (draft.Reach == Lan && port == draft.HttpsPort)
            return $"Port {port} is the HTTPS port; choose another one.";
        return draft.Reach == Domain && WebPorts.Contains(port) ? $"Port {port} is one of the ports of the bundled Caddy (80 and 443). Choose another one." : null;
    }

    private static string? ValidateDomainOrUrl(string value) =>
        value.Contains("://", StringComparison.Ordinal)
            ? Validation.Url(value) ?? (new Uri(value).Scheme == "https" ? null : "Browsers must open Marshal over https; use an https:// address.")
            : Validation.Domain(value);

    private static string? ValidateSubnet(string value) =>
        HostFacts.Parse(new Dictionary<string, string> { ["networks"] = "x=" + value }).IsSuccess ? null : $"{value} is not a subnet such as 172.20.0.0/16.";

    private int FreePort(int start, int except)
    {
        int port = start;
        while (host.UsedPorts.Contains(port) || port == except)
            port++;
        return port;
    }

    // Works out everything the files are written from.
    private void Plan(SetupDraft draft, ISetupPrompter prompter)
    {
        draft.HostTimeZone = host.TimeZone;
        if (draft.HttpPort != DefaultHttpPort)
            prompter.Note(SetupNoteKind.Info, $"Port {DefaultHttpPort} is in use on this host: Marshal's plain HTTP port (Home Assistant and other clients with a token) is {draft.HttpPort.ToString(CultureInfo.InvariantCulture)}.");
        if (draft.ReachIsInstalled)
        {
            KeepInstalled(draft, draft.Installed!);
            return;
        }

        draft.LocalCertificate = false;
        draft.LocalNames = [];
        draft.CaddyDomain = "";
        draft.CaddyAddress = "";
        draft.PinnedSubnet = "";
        draft.ExternalNetwork = "";
        draft.TrustedProxies = [];
        draft.PathBase = "";
        draft.ServerDomain = "";

        switch (draft.Reach)
        {
            case Lan:
                PlanLan(draft, prompter);
                break;
            case Domain:
                draft.CaddyDomain = draft.PublicDomain;
                draft.PinnedSubnet = host.Subnet;
                draft.CaddyAddress = HostFacts.ProxyAddress(host.Subnet);
                draft.TrustedProxies = [draft.CaddyAddress];
                draft.PublicUrl = $"https://{draft.PublicDomain}/";
                draft.ServerDomain = RealName(draft.PublicDomain);
                break;
            default:
                PlanProxy(draft, prompter);
                break;
        }
    }

    // Working it out again would drop what the operator added since: names of the certificate, another trusted proxy, another public URL.
    private static void KeepInstalled(SetupDraft draft, SetupDraft installed)
    {
        (draft.LocalCertificate, draft.LocalNames) = (installed.LocalCertificate, installed.LocalNames);
        (draft.CaddyDomain, draft.CaddyAddress) = (installed.CaddyDomain, installed.CaddyAddress);
        (draft.PinnedSubnet, draft.ExternalNetwork, draft.TrustedProxies) = (installed.PinnedSubnet, installed.ExternalNetwork, installed.TrustedProxies);
        (draft.PublicUrl, draft.PathBase, draft.ServerDomain) = (installed.PublicUrl, installed.PathBase, installed.ServerDomain);
    }

    private void PlanLan(SetupDraft draft, ISetupPrompter prompter) =>
        PlanLanCertificate(draft, host, text => prompter.Note(SetupNoteKind.Warning, text));

    /// <summary>
    /// Marshal's own certificate for the LAN: the names it covers (the address, the host name when it can be one, and localhost)
    /// and the link browsers open. The wizard and `marshal init --upgrade` share it, so both make the same certificate.
    /// </summary>
    internal static void PlanLanCertificate(SetupDraft draft, HostFacts host, Action<string> warn)
    {
        draft.LocalCertificate = true;

        // A host name that is no valid certificate name (an underscore, for example) would fail the validation at the end.
        string name = host.Name;
        if (name.Length > 0 && !CertificateName.TryParse(name, out _))
        {
            warn($"The host name \"{name}\" cannot be a name in a certificate, so it is left out: browsers open Marshal by its address or as localhost.");
            name = "";
        }

        // Names added to the certificate since the install stay; its old address goes.
        IEnumerable<string> added = draft.Installed?.LocalNames.Where(entry => !IPAddress.TryParse(entry, out _)) ?? [];
        draft.LocalNames = [.. new[] { draft.HostAddress, name, "localhost" }.Concat(added).Where(entry => entry.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        string reached = draft.HostAddress.Length > 0 ? draft.HostAddress : name.Length > 0 ? name : "localhost";
        draft.PublicUrl = $"https://{reached}:{draft.HttpsPort.ToString(CultureInfo.InvariantCulture)}/";
    }

    private void PlanProxy(SetupDraft draft, ISetupPrompter prompter)
    {
        // A missing or invalid answer was reported by the prompter (the run fails after the last step): nothing to plan from it.
        string address = draft.PublicDomain.Contains("://", StringComparison.Ordinal) ? draft.PublicDomain : $"https://{draft.PublicDomain}/";
        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? url))
            return;

        draft.PublicUrl = url.GetLeftPart(UriPartial.Path).EndsWith('/') ? url.GetLeftPart(UriPartial.Path) : url.GetLeftPart(UriPartial.Path) + "/";
        draft.PathBase = url.AbsolutePath.TrimEnd('/');
        draft.ServerDomain = RealName(url.Host);

        switch (draft.ProxyLocation)
        {
            case "container":
                draft.ExternalNetwork = draft.ProxyNetwork;
                draft.TrustedProxies = [host.Networks.FirstOrDefault(network => network.Name == draft.ProxyNetwork)?.Subnet ?? draft.ProxySubnet];
                break;
            case "machine":
                draft.TrustedProxies = Validation.SplitList(draft.ProxyAddress);
                break;
            default:
                // A proxy outside Docker connects through the published port: Marshal sees the gateway of its network.
                draft.PinnedSubnet = host.Subnet;
                draft.TrustedProxies = [HostFacts.Gateway(host.Subnet)];
                prompter.Note(SetupNoteKind.Warning, "A proxy on this host reaches Marshal on its published HTTP port through the Docker gateway, so Marshal trusts that address. With Docker Desktop or rootless Docker every client of the plain HTTP port looks like the gateway; the bundled Caddy avoids that.");
                break;
        }
    }

    // Passkeys need a real name: not an address, not a single word.
    private static string RealName(string host) =>
        host.Contains('.', StringComparison.Ordinal) && !IPAddress.TryParse(host, out _) ? host : "";
}
