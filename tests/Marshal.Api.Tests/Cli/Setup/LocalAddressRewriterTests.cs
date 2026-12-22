using Marshal.Api.Cli.Setup;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class LocalAddressRewriterTests
{
    [Theory]
    [InlineData("http://localhost:11434", "http://host.docker.internal:11434/")]
    [InlineData("http://127.0.0.1:8123/", "http://host.docker.internal:8123/")]
    [InlineData("http://[::1]:8080/v1", "http://host.docker.internal:8080/v1")]
    [InlineData("HTTP://LocalHost:8123", "http://host.docker.internal:8123/")]
    [InlineData("http://127.0.0.2:9000", "http://host.docker.internal:9000/")]
    public void LoopbackAddresses_PointToTheHost(string url, string expected)
    {
        LocalAddressRewriter.Result result = LocalAddressRewriter.Rewrite(url);

        Assert.True(result.Changed);
        Assert.Equal(expected, result.Url);
    }

    [Theory]
    [InlineData("http://ollama:11434")]
    [InlineData("http://10.0.0.5:8123")]
    [InlineData("http://localhostx:8123")]
    [InlineData("https://ha.example.com")]
    [InlineData("http://homeassistant.local:8123")]
    [InlineData("not a url")]
    public void OtherAddresses_AreUnchanged(string url)
    {
        LocalAddressRewriter.Result result = LocalAddressRewriter.Rewrite(url);

        Assert.False(result.Changed);
        Assert.Equal(url, result.Url);
    }
}
