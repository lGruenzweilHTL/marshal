using System.Security.Cryptography;

namespace Marshal.Core.Configuration.Editing;

/// <summary>The version of a config file: lowercase hex SHA-256 of its bytes, or <see cref="Absent"/> when it does not exist.</summary>
public static class ConfigFileVersion
{
    /// <summary>The version of a file that does not exist. Creating a file expects it, so creation uses the same check as a change.</summary>
    public const string Absent = "absent";

    /// <summary>The version of a file with these bytes.</summary>
    public static string Of(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
