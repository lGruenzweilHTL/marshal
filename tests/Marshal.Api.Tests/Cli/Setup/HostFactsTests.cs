using Marshal.Api.Cli.Setup;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class HostFactsTests
{
    [Fact]
    public void Parse_ReadsEveryOptionAndIsOptionalAsAWhole()
    {
        Marshal.Abstractions.Result<HostFacts> facts = HostFacts.Parse(new Dictionary<string, string>
        {
            ["host-address"] = "10.0.0.35",
            ["host-name"] = "claude-dev",
            ["host-timezone"] = "Europe/Vienna",
            ["gpu"] = "yes",
            ["free-disk"] = "120",
            ["memory"] = "16",
            ["used-ports"] = "80, 8443",
            ["networks"] = "proxy=172.20.0.0/16,web=172.21.0.0/24",
            ["network-subnet"] = "172.30.1.0/24",
            ["host-gid"] = "1001",
        });

        Assert.True(facts.IsSuccess, facts.IsFailure ? facts.Error.Message : "");
        Assert.Equal(("10.0.0.35", "claude-dev", "Europe/Vienna", true, 120, 16), (facts.Value.Address, facts.Value.Name, facts.Value.TimeZone, facts.Value.Gpu, facts.Value.FreeDiskGb, facts.Value.MemoryGb));
        Assert.Equal([80, 8443], facts.Value.UsedPorts);
        Assert.Equal([new DockerNetwork("proxy", "172.20.0.0/16"), new DockerNetwork("web", "172.21.0.0/24")], facts.Value.Networks);
        Assert.Equal("172.30.1.0/24", facts.Value.Subnet);
        Assert.Equal(1001, facts.Value.Gid);

        HostFacts none = HostFacts.Parse(new Dictionary<string, string>()).Value;
        Assert.Null(none.Gpu);
        Assert.Null(none.FreeDiskGb);
        Assert.Null(none.Gid);
        Assert.Equal("172.29.77.0/24", none.Subnet);
    }

    [Theory]
    [InlineData("host-address", "10.0.0.300")]
    [InlineData("gpu", "maybe")]
    [InlineData("host-gid", "staff")]
    [InlineData("free-disk", "lots")]
    [InlineData("memory", "-1")]
    [InlineData("used-ports", "80,http")]
    [InlineData("networks", "proxy")]
    [InlineData("networks", "proxy=10.0.0.0/33")]
    [InlineData("network-subnet", "10.0.0.0/8")]
    [InlineData("network-subnet", "not-a-subnet")]
    public void Parse_NamesTheOptionThatIsWrong(string option, string value)
    {
        Marshal.Abstractions.Result<HostFacts> facts = HostFacts.Parse(new Dictionary<string, string> { [option] = value });

        Assert.True(facts.IsFailure);
        Assert.Contains("--" + option, facts.Error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("172.29.77.0/24", "172.29.77.1", "172.29.77.0/25", "172.29.77.129")]
    [InlineData("10.99.0.0/16", "10.99.0.1", "10.99.0.0/17", "10.99.128.1")]
    [InlineData("10.99.0.0/29", "10.99.0.1", "10.99.0.0/30", "10.99.0.5")]
    public void Subnet_HasTheGatewayFirst_DynamicAddressesInTheLowerHalf_AndTheBundledProxyInTheUpperHalf(string subnet, string gateway, string range, string proxy)
    {
        Assert.Equal((gateway, range, proxy), (HostFacts.Gateway(subnet), HostFacts.DynamicRange(subnet), HostFacts.ProxyAddress(subnet)));
    }
}
