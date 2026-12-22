namespace Marshal.Api.Hosting;

/// <summary>
/// HTTP settings (<c>http</c>). The API version is never configurable; only the base path is.
/// </summary>
public sealed class HttpOptions
{
    /// <summary>Prefix of every route behind a reverse proxy, e.g. <c>/marshal</c>.</summary>
    public string? PathBase { get; set; }

    /// <summary>
    /// Honor <c>X-Forwarded-Proto/-Host/-For</c> from the TLS reverse proxy in front of Marshal (LAN / VPN only), so
    /// secure cookies, OIDC redirect URIs and the passkey relying party see the public https origin.
    /// </summary>
    public bool TrustForwardedHeaders { get; set; } = true;

    /// <summary>
    /// Reverse proxies whose forwarded headers are honored, as addresses or CIDR networks. Loopback is always trusted
    /// while <see cref="TrustForwardedHeaders"/> is on.
    /// </summary>
    public List<string> TrustedProxies { get; set; } = [];

    /// <summary>Marshal's own HTTPS listener with a certificate it creates and renews (LAN installs without a domain).</summary>
    public Tls.LocalCertificateOptions LocalCertificate { get; set; } = new();

    /// <summary>Kestrel listen URLs.</summary>
    public string Urls { get; set; } = "http://0.0.0.0:8080";
}
