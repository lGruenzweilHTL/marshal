using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Marshal.Api.Hosting;
using Marshal.Api.Tls;
using Marshal.Core.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Api.Tests.Tls;

public sealed class LocalCertificateStoreTests : IDisposable
{
    private readonly string data = Directory.CreateTempSubdirectory("marshal-tls-").FullName;
    private readonly FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger log = new();

    public void Dispose() => Directory.Delete(data, recursive: true);

    private string TlsFolder => Path.Combine(data, "tls");

    private LocalCertificateStore Create(params string[] names) => Create(time, names);

    private LocalCertificateStore Create(TimeProvider clock, string[] names) =>
        new(Options.Create(new PathsOptions { Data = data }),
            Options.Create(new HttpOptions { LocalCertificate = { Enabled = true, Names = [.. names] } }),
            clock, log);

    private static string[] LanNames => ["marshal.lan", "10.0.0.35"];

    [Fact]
    public void Ensure_FirstStart_CreatesServerCertificateForNamesAndAddresses()
    {
        LocalCertificateStore store = Create(LanNames);

        store.Ensure();

        X509Certificate2 server = store.Current;
        Assert.True(server.HasPrivateKey);
        string[] sans = SubjectAlternativeNames(server);
        Assert.Contains("DNS:marshal.lan", sans);
        Assert.Contains("IP:10.0.0.35", sans);
        Assert.Equal(2, sans.Length);
        var usage = (X509EnhancedKeyUsageExtension)server.Extensions.Single(extension => extension is X509EnhancedKeyUsageExtension);
        Assert.Equal(["1.3.6.1.5.5.7.3.1"], usage.EnhancedKeyUsages.Cast<Oid>().Select(oid => oid.Value));
        var basic = (X509BasicConstraintsExtension)server.Extensions.Single(extension => extension is X509BasicConstraintsExtension);
        Assert.False(basic.CertificateAuthority);
        Assert.True(((X509KeyUsageExtension)server.Extensions.Single(extension => extension is X509KeyUsageExtension)).KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature));
    }

    [Fact]
    public void Ensure_ServerCertificate_Lasts397DaysAndChainsToTheRoot()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();

        TimeSpan lifetime = store.Current.NotAfter.ToUniversalTime() - store.Current.NotBefore.ToUniversalTime();
        Assert.InRange(lifetime.TotalDays, 396.9, 397.0);
        Assert.True(store.Current.NotBefore.ToUniversalTime() <= time.GetUtcNow().UtcDateTime);
        Assert.True(BuildChain(store.Current, RootOf(store), out _));
    }

    [Fact]
    public void Ensure_Root_IsACriticalCaWithKeyCertSignAndNameConstraints()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();
        X509Certificate2 root = RootOf(store);

        var basic = (X509BasicConstraintsExtension)root.Extensions.Single(extension => extension is X509BasicConstraintsExtension);
        Assert.True(basic.Critical);
        Assert.True(basic.CertificateAuthority);
        var usage = (X509KeyUsageExtension)root.Extensions.Single(extension => extension is X509KeyUsageExtension);
        Assert.True(usage.Critical);
        Assert.True(usage.KeyUsages.HasFlag(X509KeyUsageFlags.KeyCertSign));
        X509Extension constraints = root.Extensions["2.5.29.30"]!;
        Assert.True(constraints.Critical);
        Assert.InRange((root.NotAfter - root.NotBefore).TotalDays, 3650, 3652);
        Assert.False(root.HasPrivateKey, "RootPem and the exported root hold no private key");
        Assert.DoesNotContain("PRIVATE KEY", store.RootPem, StringComparison.Ordinal);
    }

    [Fact]
    public void Root_NameConstraints_RefuseACertificateForAForeignNameOrAddress()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();
        X509Certificate2 root = RootOf(store);

        X509Certificate2 ownName = IssueWithRootKey("marshal.lan", null);
        X509Certificate2 subdomain = IssueWithRootKey("app.marshal.lan", null);
        X509Certificate2 ownAddress = IssueWithRootKey(null, IPAddress.Parse("10.0.0.35"));
        X509Certificate2 foreignName = IssueWithRootKey("bank.example.com", null);
        X509Certificate2 foreignAddress = IssueWithRootKey(null, IPAddress.Parse("10.0.0.36"));

        Assert.True(BuildChain(ownName, root, out _));
        Assert.True(BuildChain(subdomain, root, out _), "A DNS constraint also permits subdomains");
        Assert.True(BuildChain(ownAddress, root, out _));
        Assert.False(BuildChain(foreignName, root, out X509ChainStatusFlags nameFlags));
        Assert.True(nameFlags.HasFlag(X509ChainStatusFlags.HasNotPermittedNameConstraint));
        Assert.False(BuildChain(foreignAddress, root, out X509ChainStatusFlags addressFlags));
        Assert.True(addressFlags.HasFlag(X509ChainStatusFlags.HasNotPermittedNameConstraint));
    }

    [Fact]
    public void Root_OnlyAddresses_StillRefusesAnyDnsName()
    {
        LocalCertificateStore store = Create("10.0.0.35");
        store.Ensure();
        X509Certificate2 root = RootOf(store);

        Assert.True(BuildChain(IssueWithRootKey(null, IPAddress.Parse("10.0.0.35")), root, out _));
        Assert.False(BuildChain(IssueWithRootKey("bank.example.com", null), root, out _));
    }

    [Fact]
    public void Root_OnlyDnsNames_StillRefusesAnyAddress()
    {
        LocalCertificateStore store = Create("marshal.lan");
        store.Ensure();
        X509Certificate2 root = RootOf(store);

        Assert.True(BuildChain(IssueWithRootKey("marshal.lan", null), root, out _));
        Assert.False(BuildChain(IssueWithRootKey(null, IPAddress.Parse("192.168.1.1")), root, out _));
    }

    [Fact]
    public void Root_Ipv6Address_IsConstrainedToExactlyThatAddress()
    {
        LocalCertificateStore store = Create("fd00::35");
        store.Ensure();
        X509Certificate2 root = RootOf(store);

        Assert.True(BuildChain(IssueWithRootKey(null, IPAddress.Parse("fd00::35")), root, out _));
        Assert.False(BuildChain(IssueWithRootKey(null, IPAddress.Parse("fd00::36")), root, out _));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Ensure_Files_AreOwnerOnlyAndWrittenAtomically()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses Unix file modes.");
        Create(LanNames).Ensure();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(TlsFolder));
        string[] files = Directory.GetFiles(TlsFolder);
        Assert.Equal(["root.pem", "server.pem"], files.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        foreach (string file in files)
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Ensure_LooseFolderMode_IsTightened()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Uses Unix file modes.");
        Directory.CreateDirectory(TlsFolder);
        File.SetUnixFileMode(TlsFolder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        Create(LanNames).Ensure();

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(TlsFolder));
    }

    [Fact]
    public void Ensure_AfterRestart_ServesTheSameCertificates()
    {
        LocalCertificateStore first = Create(LanNames);
        first.Ensure();
        string server = first.Current.Thumbprint;
        string root = RootOf(first).Thumbprint;
        time.Advance(TimeSpan.FromDays(3));

        LocalCertificateStore second = Create(LanNames);
        second.Ensure();

        Assert.Equal(server, second.Current.Thumbprint);
        Assert.Equal(root, RootOf(second).Thumbprint);
        Assert.Equal(first.RootPem, second.RootPem);
    }

    [Fact]
    public void Ensure_NamesInADifferentOrderOrCase_ReuseTheCertificate()
    {
        LocalCertificateStore first = Create("marshal.lan", "10.0.0.35");
        first.Ensure();

        LocalCertificateStore second = Create("10.0.0.35", "Marshal.LAN");
        second.Ensure();

        Assert.Equal(first.Current.Thumbprint, second.Current.Thumbprint);
    }

    [Fact]
    public void Ensure_MoreThan30DaysLeft_DoesNotRenew()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();
        string before = store.Current.Thumbprint;

        time.Advance(TimeSpan.FromDays(366));
        store.Ensure();

        Assert.Equal(before, store.Current.Thumbprint);
    }

    [Fact]
    public void Ensure_LessThan30DaysLeft_RenewsFromTheSameRootWithoutARestart()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();
        string before = store.Current.Thumbprint;
        string root = RootOf(store).Thumbprint;

        time.Advance(TimeSpan.FromDays(368));
        store.Ensure();

        Assert.NotEqual(before, store.Current.Thumbprint);
        Assert.Equal(root, RootOf(store).Thumbprint);
        Assert.True(BuildChain(store.Current, RootOf(store), out _));
        Assert.True(store.Current.NotAfter.ToUniversalTime() > time.GetUtcNow().UtcDateTime.AddDays(390));
        // The renewed certificate is on disk too, so a restart serves it.
        LocalCertificateStore restarted = Create(LanNames);
        restarted.Ensure();
        Assert.Equal(store.Current.Thumbprint, restarted.Current.Thumbprint);
    }

    [Fact]
    public void Ensure_ExpiredServerCertificate_IsReplaced()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();
        string before = store.Current.Thumbprint;

        time.Advance(TimeSpan.FromDays(500));
        store.Ensure();

        Assert.NotEqual(before, store.Current.Thumbprint);
    }

    [Fact]
    public void Ensure_RootEndsBeforeAFullServerLifetime_RenewsUntilTheEndOfTheRoot()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();
        X509Certificate2 root = RootOf(store);

        time.Advance(TimeSpan.FromDays(3650 - 200));
        store.Ensure();

        Assert.Equal(root.Thumbprint, RootOf(store).Thumbprint);
        Assert.Equal(root.NotAfter, store.Current.NotAfter);
        Assert.True(BuildChain(store.Current, RootOf(store), out _));
    }

    [Fact]
    public void Ensure_ClockSetBackBeforeTheRootStarts_StillIssuesACertificate()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();
        X509Certificate2 root = RootOf(store);
        File.Delete(Path.Combine(TlsFolder, "server.pem"));

        // FakeTimeProvider only moves forward, so a second one is a few hours earlier.
        var earlier = new FakeTimeProvider(time.GetUtcNow().AddHours(-6));
        LocalCertificateStore restarted = Create(earlier, LanNames);
        restarted.Ensure();

        Assert.Equal(root.Thumbprint, RootOf(restarted).Thumbprint);
        Assert.Equal(root.NotBefore, restarted.Current.NotBefore);
    }

    [Fact]
    public void Ensure_RootEndsSoon_CreatesANewRootAndLogsIt()
    {
        LocalCertificateStore store = Create(LanNames);
        store.Ensure();
        string root = RootOf(store).Thumbprint;

        time.Advance(TimeSpan.FromDays(3650 - 20));
        store.Ensure();

        Assert.NotEqual(root, RootOf(store).Thumbprint);
        Assert.True(BuildChain(store.Current, RootOf(store), out _));
        Assert.Contains(log.Messages, message => message.Contains("new root", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Ensure_ChangedAddress_IssuesACertificateForIt()
    {
        LocalCertificateStore first = Create("10.0.0.35");
        first.Ensure();

        LocalCertificateStore second = Create("10.0.0.36");
        second.Ensure();

        Assert.Equal(["IP:10.0.0.36"], SubjectAlternativeNames(second.Current));
        // The old root did not permit the new address, so there is a new root, and it is logged.
        Assert.NotEqual(first.RootPem, second.RootPem);
        Assert.True(BuildChain(second.Current, RootOf(second), out _));
        Assert.Contains(log.Messages, message => message.Contains("new root", StringComparison.OrdinalIgnoreCase) && message.Contains("10.0.0.36", StringComparison.Ordinal));
    }

    [Fact]
    public void Ensure_NamesTheRootAlreadyPermits_KeepTheRoot()
    {
        LocalCertificateStore first = Create("marshal.lan", "10.0.0.35");
        first.Ensure();
        string firstRoot = RootOf(first).Thumbprint;

        LocalCertificateStore second = Create("10.0.0.35");
        second.Ensure();

        Assert.Equal(firstRoot, RootOf(second).Thumbprint);
        Assert.Equal(["IP:10.0.0.35"], SubjectAlternativeNames(second.Current));
    }

    [Theory]
    [InlineData("server.pem", "garbage")]
    [InlineData("server.pem", "")]
    [InlineData("root.pem", "garbage")]
    [InlineData("root.pem", "")]
    public void Ensure_CorruptFile_CreatesNewFilesAndLogsInsteadOfFailing(string file, string content)
    {
        Create(LanNames).Ensure();
        File.WriteAllText(Path.Combine(TlsFolder, file), content);

        LocalCertificateStore store = Create(LanNames);
        store.Ensure();

        Assert.True(BuildChain(store.Current, RootOf(store), out _));
        Assert.Contains(log.Messages, message => message.Contains(file, StringComparison.Ordinal));
        Assert.Contains("BEGIN CERTIFICATE", File.ReadAllText(Path.Combine(TlsFolder, file)), StringComparison.Ordinal);
    }

    [Fact]
    public void Ensure_HalfWrittenServerFile_CertificateWithoutKey_IsReplacedKeepingTheRoot()
    {
        LocalCertificateStore first = Create(LanNames);
        first.Ensure();
        string root = RootOf(first).Thumbprint;
        string path = Path.Combine(TlsFolder, "server.pem");
        string text = File.ReadAllText(path);
        File.WriteAllText(path, text[..text.IndexOf("-----BEGIN PRIVATE KEY", StringComparison.Ordinal)]);

        LocalCertificateStore store = Create(LanNames);
        store.Ensure();

        Assert.True(store.Current.HasPrivateKey);
        Assert.Equal(root, RootOf(store).Thumbprint);
        Assert.NotEqual(first.Current.Thumbprint, store.Current.Thumbprint);
    }

    [Fact]
    public void Ensure_ServerKeyOfAnotherCertificate_IsReplaced()
    {
        LocalCertificateStore first = Create(LanNames);
        first.Ensure();
        string path = Path.Combine(TlsFolder, "server.pem");
        string text = File.ReadAllText(path);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(path, text[..text.IndexOf("-----BEGIN PRIVATE KEY", StringComparison.Ordinal)] + other.ExportPkcs8PrivateKeyPem());

        LocalCertificateStore store = Create(LanNames);
        store.Ensure();

        Assert.NotEqual(first.Current.Thumbprint, store.Current.Thumbprint);
        Assert.True(BuildChain(store.Current, RootOf(store), out _));
    }

    [Fact]
    public void Ensure_ServerCertificateSignedByAnotherRoot_IsReplaced()
    {
        LocalCertificateStore first = Create(LanNames);
        first.Ensure();
        string server = File.ReadAllText(Path.Combine(TlsFolder, "server.pem"));
        // A second install's root replaces this one's file; the old server certificate no longer chains to it.
        string otherData = Directory.CreateTempSubdirectory("marshal-tls-other-").FullName;
        try
        {
            new LocalCertificateStore(Options.Create(new PathsOptions { Data = otherData }),
                Options.Create(new HttpOptions { LocalCertificate = { Enabled = true, Names = [.. LanNames] } }), time, log).Ensure();
            File.Copy(Path.Combine(otherData, "tls", "root.pem"), Path.Combine(TlsFolder, "root.pem"), overwrite: true);
        }
        finally
        {
            Directory.Delete(otherData, recursive: true);
        }

        LocalCertificateStore store = Create(LanNames);
        store.Ensure();

        Assert.NotEqual(server, File.ReadAllText(Path.Combine(TlsFolder, "server.pem")));
        Assert.True(BuildChain(store.Current, RootOf(store), out _));
    }

    [Fact]
    public void Ensure_LeftoverTemporaryFiles_AreNotUsedAndNotKept()
    {
        Create(LanNames).Ensure();
        File.WriteAllText(Path.Combine(TlsFolder, "server.pem.tmp"), "half");

        LocalCertificateStore store = Create(LanNames);
        store.Ensure();

        Assert.True(store.Current.HasPrivateKey);
        Assert.DoesNotContain(Directory.GetFiles(TlsFolder), file => file.EndsWith(".tmp", StringComparison.Ordinal));
    }

    [Fact]
    public void Current_BeforeEnsure_IsCreatedOnFirstUse()
    {
        LocalCertificateStore store = Create(LanNames);

        Assert.True(store.Current.HasPrivateKey);
        Assert.True(File.Exists(Path.Combine(TlsFolder, "server.pem")));
    }

    [Fact]
    public void Ensure_PrivateKeys_NeverLeaveTheTlsFolder()
    {
        Create(LanNames).Ensure();

        Assert.Equal(["tls"], Directory.GetFileSystemEntries(data).Select(Path.GetFileName));
    }

    private X509Certificate2 RootOf(LocalCertificateStore store) => X509Certificate2.CreateFromPem(store.RootPem);

    /// <summary>A certificate for the given name or address, signed with the private key from the root file, as a thief of the key would.</summary>
    private X509Certificate2 IssueWithRootKey(string? dns, IPAddress? address)
    {
        string bundle = File.ReadAllText(Path.Combine(TlsFolder, "root.pem"));
        using var root = X509Certificate2.CreateFromPem(bundle, bundle);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=foreign", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        if (dns is not null)
            names.AddDnsName(dns);
        if (address is not null)
            names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        using X509Certificate2 signed = request.Create(root, time.GetUtcNow().AddHours(-1), time.GetUtcNow().AddDays(30), RandomNumberGenerator.GetBytes(8));
        return signed.CopyWithPrivateKey(key);
    }

    private bool BuildChain(X509Certificate2 leaf, X509Certificate2 root, out X509ChainStatusFlags flags)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(root);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationTime = time.GetUtcNow().UtcDateTime;
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid("1.3.6.1.5.5.7.3.1"));
        bool valid = chain.Build(leaf);
        flags = chain.ChainStatus.Aggregate(X509ChainStatusFlags.NoError, (all, status) => all | status.Status);
        return valid;
    }

    /// <summary>The names as <c>DNS:name</c> and <c>IP:address</c>, read from the encoded extension.</summary>
    private static string[] SubjectAlternativeNames(X509Certificate2 certificate)
    {
        System.Formats.Asn1.AsnReader reader = new System.Formats.Asn1.AsnReader(certificate.Extensions["2.5.29.17"]!.RawData, System.Formats.Asn1.AsnEncodingRules.DER).ReadSequence();
        var names = new List<string>();
        while (reader.HasData)
        {
            System.Formats.Asn1.Asn1Tag tag = reader.PeekTag();
            if (tag.TagValue == 2)
                names.Add("DNS:" + reader.ReadCharacterString(System.Formats.Asn1.UniversalTagNumber.IA5String, tag));
            else
                names.Add("IP:" + new IPAddress(reader.ReadOctetString(tag)));
        }

        return [.. names];
    }

    private sealed class CapturingLogger : ILogger<LocalCertificateStore>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
