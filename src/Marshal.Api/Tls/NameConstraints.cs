using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography.X509Certificates;

namespace Marshal.Api.Tls;

/// <summary>
/// The X.509 name constraints extension (RFC 5280, 4.2.1.10) of the local root, which .NET has no builder for. The root permits
/// exactly the configured DNS names (and, as a DNS constraint always does, their subdomains) and addresses (as /32 or /128).
/// A type without names is excluded as a whole, because a constraint on one type leaves the other types unrestricted.
/// </summary>
internal static class NameConstraints
{
    public const string Oid = "2.5.29.30";

    private static readonly Asn1Tag Permitted = new(TagClass.ContextSpecific, 0, isConstructed: true);
    private static readonly Asn1Tag Excluded = new(TagClass.ContextSpecific, 1, isConstructed: true);
    private static readonly Asn1Tag DnsName = new(TagClass.ContextSpecific, 2);
    private static readonly Asn1Tag IpAddress = new(TagClass.ContextSpecific, 7);

    public static X509Extension Build(IReadOnlyList<CertificateName> names)
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            using (writer.PushSequence(Permitted))
            {
                foreach (CertificateName name in names)
                {
                    using (writer.PushSequence())
                    {
                        if (name.Address is { } address)
                            writer.WriteOctetString(AddressAndMask(address), IpAddress);
                        else
                            writer.WriteCharacterString(UniversalTagNumber.IA5String, name.Text, DnsName);
                    }
                }
            }

            bool hasDns = names.Any(name => !name.IsAddress);
            bool hasV4 = names.Any(name => name.Address is { AddressFamily: System.Net.Sockets.AddressFamily.InterNetwork });
            bool hasV6 = names.Any(name => name.Address is { AddressFamily: System.Net.Sockets.AddressFamily.InterNetworkV6 });
            if (!(hasDns && hasV4 && hasV6))
            {
                using (writer.PushSequence(Excluded))
                {
                    if (!hasDns)
                    {
                        using (writer.PushSequence())
                            writer.WriteCharacterString(UniversalTagNumber.IA5String, "", DnsName);
                    }

                    if (!hasV4)
                    {
                        using (writer.PushSequence())
                            writer.WriteOctetString(new byte[8], IpAddress);
                    }

                    if (!hasV6)
                    {
                        using (writer.PushSequence())
                            writer.WriteOctetString(new byte[32], IpAddress);
                    }
                }
            }
        }

        return new X509Extension(new System.Security.Cryptography.Oid(Oid), writer.Encode(), critical: true);
    }

    /// <summary>The permitted DNS names and single addresses of a root's constraints; <c>null</c> when it has none or they cannot be read.</summary>
    public static (HashSet<string> Dns, HashSet<string> Addresses)? ReadPermitted(X509Certificate2 root)
    {
        if (root.Extensions[Oid] is not { } extension)
            return null;
        try
        {
            var dns = new HashSet<string>(StringComparer.Ordinal);
            var addresses = new HashSet<string>(StringComparer.Ordinal);
            AsnReader outer = new AsnReader(extension.RawData, AsnEncodingRules.DER).ReadSequence();
            while (outer.HasData)
            {
                Asn1Tag tag = outer.PeekTag();
                if (tag != Permitted)
                {
                    outer.ReadEncodedValue();
                    continue;
                }

                AsnReader subtrees = outer.ReadSequence(Permitted);
                while (subtrees.HasData)
                {
                    AsnReader subtree = subtrees.ReadSequence();
                    Asn1Tag name = subtree.PeekTag();
                    if (name == DnsName)
                    {
                        dns.Add(subtree.ReadCharacterString(UniversalTagNumber.IA5String, DnsName).ToLowerInvariant());
                    }
                    else if (name == IpAddress)
                    {
                        byte[] bytes = subtree.ReadOctetString(IpAddress);
                        int half = bytes.Length / 2;
                        if ((bytes.Length is 8 or 32) && bytes[half..].All(value => value == 0xFF))
                            addresses.Add(new IPAddress(bytes[..half]).ToString());
                    }
                }
            }

            return (dns, addresses);
        }
        catch (Exception exception) when (exception is AsnContentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>True when the root permits every name: a DNS name equal to or below a permitted one, an address permitted as a single host.</summary>
    public static bool Covers((HashSet<string> Dns, HashSet<string> Addresses) permitted, IEnumerable<CertificateName> names) =>
        names.All(name => name.IsAddress
            ? permitted.Addresses.Contains(name.Text)
            : permitted.Dns.Any(allowed => name.Text == allowed || name.Text.EndsWith("." + allowed, StringComparison.Ordinal)));

    private static byte[] AddressAndMask(IPAddress address)
    {
        byte[] bytes = address.GetAddressBytes();
        return [.. bytes, .. Enumerable.Repeat((byte)0xFF, bytes.Length)];
    }
}
