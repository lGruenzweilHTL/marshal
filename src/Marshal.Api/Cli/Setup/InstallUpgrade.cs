using System.Globalization;
using System.Net;
using Marshal.Api.Cli.Setup.Steps;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// The answers <c>marshal init --upgrade</c> gives for an install without asking (design D13). An install whose
/// <c>compose.yaml</c> has the layout of before 0.3.0 gets the HTTPS of this version when it is a LAN install: the certificate
/// for the host's address and name on port 8443. An install behind a proxy keeps everything it has, trust settings included.
/// An install that already has the current layout is left as it is, also one that did not get HTTPS earlier because its port was
/// taken: the installer asks that question again, an update does not.
/// </summary>
internal static class InstallUpgrade
{
    /// <summary>The port of Marshal's own HTTPS an upgrade asks for; the installer can choose another one later.</summary>
    public const int HttpsPort = ComposeRenderer.ContainerHttpsPort;

    /// <param name="Updated">The answers to write.</param>
    /// <param name="Https"><c>on</c> (enabled, to be published), <c>port</c> (8443 is taken), or <c>no</c> (not part of this install).</param>
    /// <param name="Warnings">What the operator has to know, with the way on; empty when nothing is missing.</param>
    internal sealed record Plan(SetupDraft Updated, string Https, IReadOnlyList<string> Warnings);

    public static Plan Decide(ExistingInstall existing, HostFacts host)
    {
        SetupDraft old = existing.Draft;
        string publicUrl = old.Reach == "proxy" ? old.PublicDomain : "";
        SetupDraft updated = old with { };
        if (old.HostGid == 0 && host.Gid is { } gid)
            updated.HostGid = gid;

        // Only an install that predates the HTTPS layout is moved.
        if (!ComposeRenderer.IsLegacyLayout(existing.WrittenBy))
            return new Plan(updated, old.LocalCertificate ? "on" : "no", []);

        if (!IsLan(old, publicUrl))
            return new Plan(updated, "no", []);

        if (host.UsedPorts.Contains(HttpsPort))
        {
            return new Plan(updated, "port",
            [
                string.Create(CultureInfo.InvariantCulture, $"Port {HttpsPort} is in use on this host, so Marshal's own HTTPS is not set up: logins need HTTPS, so open Marshal through a proxy, or free the port and run the installer of this version in this folder again (it asks for another port if you like)."),
            ]);
        }

        updated.Reach = "lan";
        updated.HostAddress = host.Address;
        updated.HttpsPort = HttpsPort;
        List<string> warnings = [];
        ReachStep.PlanLanCertificate(updated, host, warnings.Add);
        if (host.Address.Length == 0)
            warnings.Add("No LAN address of this host was found, so the certificate covers only its name and localhost. Run the installer of this version in this folder to give the address.");
        return new Plan(updated, "on", warnings);
    }

    // A proxy install has trusted proxies or a public URL on a name; a public URL on an address (and no proxy) is the way somebody
    // opened a LAN install, and it cannot log in over plain HTTP.
    private static bool IsLan(SetupDraft old, string publicUrl)
    {
        if (old.Reach == "lan")
            return true;
        if (old.Reach != "proxy" || old.TrustedProxies.Count > 0 || publicUrl.Length == 0)
            return false;
        return Uri.TryCreate(publicUrl, UriKind.Absolute, out Uri? url) && (IPAddress.TryParse(url.Host, out _) || url.HostNameType != UriHostNameType.Dns || !url.Host.Contains('.', StringComparison.Ordinal));
    }
}
