namespace Marshal.Api.Tls;

/// <summary>
/// <c>http.localCertificate</c>: Marshal serves HTTPS itself with a certificate it creates and renews, for the given names
/// and addresses. Off by default.
/// </summary>
public sealed class LocalCertificateOptions
{
    public bool Enabled { get; set; }

    /// <summary>DNS names and IP addresses the certificate is valid for (and the only ones its root permits).</summary>
    public List<string> Names { get; set; } = [];

    /// <summary>The HTTPS port; the plain HTTP listener of <c>http.urls</c> stays.</summary>
    public int Port { get; set; } = 8443;
}
