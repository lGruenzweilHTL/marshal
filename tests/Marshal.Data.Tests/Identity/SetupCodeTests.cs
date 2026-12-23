using Marshal.Data.Identity;

namespace Marshal.Data.Tests.Identity;

public sealed class SetupCodeTests
{
    [Fact]
    public void Generate_IsTenCharactersWithoutLookAlikes()
    {
        for (int index = 0; index < 200; index++)
        {
            string code = SetupCode.Generate();

            Assert.Equal(10, code.Length);
            Assert.All(code, character => Assert.Contains(character, SetupCode.Alphabet));
        }

        Assert.DoesNotContain(SetupCode.Alphabet, character => "01ILOilo".Contains(character, StringComparison.Ordinal));
        Assert.True(SetupCode.Alphabet.Length >= 31);
    }

    [Fact]
    public void Generate_ReturnsDifferentCodes()
    {
        Assert.Equal(100, Enumerable.Range(0, 100).Select(_ => SetupCode.Generate()).Distinct().Count());
    }

    [Fact]
    public void Verify_RightCode_IsTrueAndTheHashDoesNotContainTheCode()
    {
        string code = SetupCode.Generate();

        string hash = SetupCode.Hash(code);

        Assert.True(SetupCode.Verify(code, hash));
        Assert.DoesNotContain(code, hash, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Hash_SameCodeTwice_DiffersBecauseOfTheSalt()
    {
        string code = SetupCode.Generate();

        Assert.NotEqual(SetupCode.Hash(code), SetupCode.Hash(code));
    }

    [Theory]
    [InlineData("ABCDEFGHJK", "abcdefghjk")]
    [InlineData("ABCDEFGHJK", " ABCDE-FGHJK ")]
    [InlineData("ABCDEFGHJK", "abcde fghjk")]
    public void Verify_IgnoresCaseSpacesAndDashes(string code, string typed)
    {
        Assert.True(SetupCode.Verify(typed, SetupCode.Hash(code)));
    }

    [Theory]
    [InlineData("ABCDEFGHJL")]
    [InlineData("ABCDEFGHJ")]
    [InlineData("")]
    [InlineData("   ")]
    public void Verify_WrongCode_IsFalse(string typed)
    {
        Assert.False(SetupCode.Verify(typed, SetupCode.Hash("ABCDEFGHJK")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a hash")]
    [InlineData("v1.1.AAAA.AAAA")]
    public void Verify_MissingOrBrokenHash_IsFalse(string? hash)
    {
        Assert.False(SetupCode.Verify("ABCDEFGHJK", hash));
    }

    [Fact]
    public void Verify_NullCode_IsFalse()
    {
        Assert.False(SetupCode.Verify(null, SetupCode.Hash("ABCDEFGHJK")));
    }
}
