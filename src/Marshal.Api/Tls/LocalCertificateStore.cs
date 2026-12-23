using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Marshal.Api.Hosting;
using Marshal.Core.Configuration;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Tls;

/// <summary>
/// Creates, reuses and renews the local HTTPS certificate in <c>&lt;data&gt;/tls</c>: <c>root.pem</c> (the root with its key,
/// 10 years, name constraints for exactly the configured names) and <c>server.pem</c> (the server certificate with its key,
/// 397 days, renewed 30 days before its end from the same root). Each file holds certificate and key together, so a single
/// atomic replace can never leave a certificate next to the wrong key. The folder is 700 and the files 600. A file that cannot
/// be read is replaced and logged; it never stops the start.
/// </summary>
internal sealed partial class LocalCertificateStore(IOptions<PathsOptions> paths, IOptions<HttpOptions> http, TimeProvider time, ILogger<LocalCertificateStore> logger) : ILocalCertificateSource
{
    private const string RootFile = "root.pem";
    private const string ServerFile = "server.pem";
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);
    private static readonly TimeSpan ServerLifetime = TimeSpan.FromDays(397);
    private static readonly TimeSpan RootLifetime = TimeSpan.FromDays(3650);
    private static readonly TimeSpan BackDate = TimeSpan.FromHours(1);

    private readonly Lock gate = new();
    private X509Certificate2? server;
    private X509Certificate2? root;

    public X509Certificate2 Current => Volatile.Read(ref server) ?? EnsureAndGet().Server;

    public string RootPem => (Volatile.Read(ref root) ?? EnsureAndGet().Root).ExportCertificatePem();

    private string Folder => Path.Combine(paths.Value.Data, "tls");

    /// <summary>Creates what is missing or unusable and swaps in a renewed certificate. Safe to call at any time.</summary>
    public void Ensure()
    {
        lock (gate)
        {
            DateTime now = time.GetUtcNow().UtcDateTime;
            List<CertificateName> names = CertificateName.ParseAll(http.Value.LocalCertificate.Names);
            PrepareFolder();

            (X509Certificate2 rootPublic, X509Certificate2 rootWithKey) = LoadOrCreateRoot(names, now);
            X509Certificate2? loaded = LoadServer(rootPublic, names, now);
            if (loaded is null)
            {
                loaded = CreateServer(rootWithKey, names, now);
                WriteBundle(ServerFile, loaded);
                string joined = Join(names);
                DateTime ends = loaded.NotAfter.ToUniversalTime();
                LogServerCreated(joined, ends);
            }

            Volatile.Write(ref root, rootPublic);
            Volatile.Write(ref server, loaded);
            rootWithKey.Dispose();
        }
    }

    private (X509Certificate2 Server, X509Certificate2 Root) EnsureAndGet()
    {
        Ensure();
        return (Volatile.Read(ref server)!, Volatile.Read(ref root)!);
    }

    private (X509Certificate2 Public, X509Certificate2 WithKey) LoadOrCreateRoot(List<CertificateName> names, DateTime now)
    {
        X509Certificate2? existing = TryLoad(RootFile);
        string? why = null;
        if (existing is not null)
        {
            if (existing.NotAfter.ToUniversalTime() - now < RenewBefore)
                why = "the old root ends soon";
            else if (existing.NotBefore.ToUniversalTime() > now.AddDays(1))
                why = "the old root starts in the future";
            else if (NameConstraints.ReadPermitted(existing) is not { } permitted || !NameConstraints.Covers(permitted, names))
                why = $"the configured names ({Join(names)}) are not all permitted by the old root";
            if (why is null)
                return (X509CertificateLoader.LoadCertificate(existing.RawData), existing);
            existing.Dispose();
            string reason = why;
            LogNewRoot(reason);
        }

        X509Certificate2 created = CreateRoot(names, now);
        WriteBundle(RootFile, created);
        if (existing is null)
        {
            string joined = Join(names);
            LogRootCreated(joined);
        }
        return (X509CertificateLoader.LoadCertificate(created.RawData), created);
    }

    private X509Certificate2? LoadServer(X509Certificate2 rootPublic, List<CertificateName> names, DateTime now)
    {
        X509Certificate2? existing = TryLoad(ServerFile);
        if (existing is null)
            return null;

        if (!SameNames(existing, names))
            LogServerReplaced("the configured names changed");
        else if (existing.NotAfter.ToUniversalTime() - now < RenewBefore)
            LogServerReplaced("it ends in less than 30 days");
        else if (existing.NotBefore.ToUniversalTime() > now.AddDays(1))
            LogServerReplaced("it starts in the future");
        else if (!ChainsTo(existing, rootPublic, now))
            LogServerReplaced("it does not chain to the root");
        else
            return existing;

        existing.Dispose();
        return null;
    }

    private static string Join(List<CertificateName> names) => string.Join(", ", names.Select(name => name.Text));

    private X509Certificate2? TryLoad(string file)
    {
        string path = Path.Combine(Folder, file);
        if (!File.Exists(path))
            return null;
        try
        {
            string text = File.ReadAllText(path);
            var certificate = X509Certificate2.CreateFromPem(text, text);
            if (!certificate.HasPrivateKey)
                throw new CryptographicException("the file holds no private key");
            return certificate;
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            LogUnusable(file, exception.Message);
            return null;
        }
    }

    private static bool SameNames(X509Certificate2 certificate, List<CertificateName> names)
    {
        if (certificate.Extensions["2.5.29.17"] is not { } san)
            return false;
        try
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            AsnReader reader = new AsnReader(san.RawData, AsnEncodingRules.DER).ReadSequence();
            while (reader.HasData)
            {
                Asn1Tag tag = reader.PeekTag();
                if (tag == new Asn1Tag(TagClass.ContextSpecific, 2))
                    found.Add(reader.ReadCharacterString(UniversalTagNumber.IA5String, tag).ToLowerInvariant());
                else if (tag == new Asn1Tag(TagClass.ContextSpecific, 7))
                    found.Add(new IPAddress(reader.ReadOctetString(tag)).ToString());
                else
                    return false;
            }

            return found.SetEquals(names.Select(name => name.Text));
        }
        catch (AsnContentException)
        {
            return false;
        }
    }

    private static bool ChainsTo(X509Certificate2 certificate, X509Certificate2 rootPublic, DateTime now)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(rootPublic);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = now;
        return chain.Build(certificate);
    }

    private X509Certificate2 CreateRoot(List<CertificateName> names, DateTime now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN=Marshal local root ({names[0].Text})", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: true, pathLengthConstraint: 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        request.CertificateExtensions.Add(NameConstraints.Build(names));
        using X509Certificate2 certificate = request.CreateSelfSigned(now - BackDate, now - BackDate + RootLifetime);
        return X509Certificate2.CreateFromPem(certificate.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem());
    }

    private static X509Certificate2 CreateServer(X509Certificate2 rootWithKey, List<CertificateName> names, DateTime now)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        // Not a host name: OpenSSL checks a host-like CN against the root's DNS exclusion, which an address-only root has.
        var request = new CertificateRequest("CN=Marshal local server", key, HashAlgorithmName.SHA256);
        var alternative = new SubjectAlternativeNameBuilder();
        foreach (CertificateName name in names)
        {
            if (name.Address is { } address)
                alternative.AddIpAddress(address);
            else
                alternative.AddDnsName(name.Text);
        }

        request.CertificateExtensions.Add(alternative.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, pathLengthConstraint: 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1", "Server Authentication")], critical: false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(rootWithKey, includeKeyIdentifier: true, includeIssuerAndSerial: false));
        byte[] serial = RandomNumberGenerator.GetBytes(16);
        serial[0] &= 0x7F;
        // 397 days: the longest lifetime Apple platforms accept without a public CA.
        // A certificate cannot start before or outlive its root (.NET refuses to create one), so it is cut to the root's dates.
        DateTime starts = Later(now - BackDate, rootWithKey.NotBefore.ToUniversalTime());
        DateTime ends = Earlier(now - BackDate + ServerLifetime, rootWithKey.NotAfter.ToUniversalTime());
        using X509Certificate2 certificate = request.Create(rootWithKey, starts, ends, serial);
        return X509Certificate2.CreateFromPem(certificate.ExportCertificatePem(), key.ExportPkcs8PrivateKeyPem());
    }

    private static DateTime Later(DateTime left, DateTime right) => left > right ? left : right;

    private static DateTime Earlier(DateTime left, DateTime right) => left < right ? left : right;

    private void PrepareFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(Folder);
        }
        else
        {
            const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(Folder, OwnerOnly);
            File.SetUnixFileMode(Folder, OwnerOnly);
        }

        foreach (string leftover in Directory.GetFiles(Folder, "*.tmp"))
            File.Delete(leftover);
    }

    /// <summary>Certificate and private key in one PEM file, written to a new file and moved over the old one.</summary>
    private void WriteBundle(string file, X509Certificate2 certificate)
    {
        string path = Path.Combine(Folder, file);
        string temporary = path + ".tmp";
        File.Delete(temporary);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using (var stream = new FileStream(temporary, options))
        using (var writer = new StreamWriter(stream))
        {
            using ECDsa key = certificate.GetECDsaPrivateKey() ?? throw new CryptographicException("The certificate has no ECDSA key.");
            writer.Write(certificate.ExportCertificatePem());
            writer.Write('\n');
            writer.Write(key.ExportPkcs8PrivateKeyPem());
            writer.Write('\n');
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created the local HTTPS root for {Names} in the tls folder; install it on devices with `marshal tls export`")]
    private partial void LogRootCreated(string names);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Creating a new root for the local HTTPS certificate because {Why}. Devices that trusted the old root must install the new one (`marshal tls export`)")]
    private partial void LogNewRoot(string why);

    [LoggerMessage(Level = LogLevel.Information, Message = "Created a local HTTPS certificate for {Names}, valid until {NotAfter:O}")]
    private partial void LogServerCreated(string names, DateTime notAfter);

    [LoggerMessage(Level = LogLevel.Information, Message = "Replacing the local HTTPS server certificate because {Why}")]
    private partial void LogServerReplaced(string why);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The file {File} in the tls folder cannot be used ({Reason}); creating a new one")]
    private partial void LogUnusable(string file, string reason);
}
