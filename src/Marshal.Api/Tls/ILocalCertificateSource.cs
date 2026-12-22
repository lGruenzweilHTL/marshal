using System.Security.Cryptography.X509Certificates;

namespace Marshal.Api.Tls;

/// <summary>The certificate Kestrel serves on the local HTTPS port, and the root that signed it.</summary>
public interface ILocalCertificateSource
{
    /// <summary>The server certificate with its private key; replaced in place when it is renewed.</summary>
    X509Certificate2 Current { get; }

    /// <summary>The root certificate in PEM form, without any private key.</summary>
    string RootPem { get; }
}
