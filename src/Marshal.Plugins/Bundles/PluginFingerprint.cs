using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Marshal.Plugins.Bundles;

/// <summary>
/// Identifies the exact files of a plugin: SHA-256 over the sorted paths and contents, each with its length in front so
/// that bytes cannot move between a path and a content unnoticed.
/// </summary>
public static class PluginFingerprint
{
    /// <summary>The fingerprint as lowercase hex.</summary>
    public static string Of(IEnumerable<KeyValuePair<string, byte[]>> files)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach ((string path, byte[] content) in files.OrderBy(file => file.Key, StringComparer.Ordinal))
        {
            Append(hash, Encoding.UTF8.GetBytes(path));
            Append(hash, content);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static void Append(IncrementalHash hash, ReadOnlySpan<byte> bytes)
    {
        Span<byte> length = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(length, bytes.Length);
        hash.AppendData(length);
        hash.AppendData(bytes);
    }
}
