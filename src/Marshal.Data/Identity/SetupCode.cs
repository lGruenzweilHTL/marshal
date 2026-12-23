using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Marshal.Data.Identity;

/// <summary>
/// The one-time setup code: ten characters from an alphabet without look-alikes (about 50 bits), typed in or taken
/// from a link. Stored as a salted PBKDF2 hash; comparison ignores case, spaces and dashes.
/// </summary>
public static class SetupCode
{
    /// <summary>Digits 2 to 9 and the letters except I, L and O: 31 characters.</summary>
    public const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    /// <summary>Number of characters of a code.</summary>
    public const int Length = 10;

    private const string Version = "v1";
    private const int Iterations = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    /// <summary>A new random code.</summary>
    public static string Generate() => new(RandomNumberGenerator.GetItems<char>(Alphabet, Length));

    /// <summary>The hash to store for <paramref name="code"/>.</summary>
    public static string Hash(string code)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = Derive(code, salt, Iterations, HashBytes);
        return string.Create(CultureInfo.InvariantCulture, $"{Version}.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}");
    }

    /// <summary>True when <paramref name="typed"/> is the code that <paramref name="storedHash"/> was made from.</summary>
    public static bool Verify(string? typed, string? storedHash)
    {
        if (typed is null || storedHash is null)
            return false;

        string[] parts = storedHash.Split('.');
        if (parts is not [Version, var iterationText, var saltText, var hashText]
            || !int.TryParse(iterationText, NumberStyles.None, CultureInfo.InvariantCulture, out int iterations)
            || iterations != Iterations)
        {
            return false;
        }

        try
        {
            byte[] salt = Convert.FromBase64String(saltText);
            byte[] expected = Convert.FromBase64String(hashText);
            return expected.Length == HashBytes && CryptographicOperations.FixedTimeEquals(Derive(typed, salt, iterations, expected.Length), expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Derive(string code, byte[] salt, int iterations, int length) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(Normalize(code)), salt, iterations, HashAlgorithmName.SHA256, length);

    private static string Normalize(string code) =>
        new([.. code.Where(character => character is not (' ' or '-')).Select(char.ToUpperInvariant)]);
}
