namespace Marshal.Abstractions.Tests;

// Temporary: proves CI fails on a failing test (release-pipeline task 3.2). Reverted in the next commit.
public sealed class CiRedCheckTests
{
    [Fact]
    public void Fails_on_purpose() => Assert.Fail("CI red check: this test fails on purpose.");
}
