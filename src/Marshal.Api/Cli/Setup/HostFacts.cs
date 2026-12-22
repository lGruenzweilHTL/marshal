using System.Globalization;
using System.Net;
using Marshal.Abstractions;

namespace Marshal.Api.Cli.Setup;

/// <summary>A Docker network of the host, as <c>install.sh</c> found it.</summary>
/// <param name="Name">The network's name.</param>
/// <param name="Subnet">Its IPv4 subnet in CIDR form.</param>
internal sealed record DockerNetwork(string Name, string Subnet);

/// <summary>
/// What only the host knows and the setup container cannot see: given by <c>install.sh</c> as options of <c>marshal init</c>
/// (<c>--host-address</c>, <c>--host-name</c>, <c>--host-timezone</c>, <c>--gpu</c>, <c>--free-disk</c>, <c>--memory</c>,
/// <c>--used-ports</c>, <c>--networks</c>, <c>--network-subnet</c> and <c>--host-gid</c>). Every one is optional: without it the wizard asks or
/// uses a safe default.
/// </summary>
internal sealed record HostFacts
{
    /// <summary>The subnet pinned for the compose network when <c>install.sh</c> picked none.</summary>
    public const string DefaultSubnet = "172.29.77.0/24";

    /// <summary>The LAN address of the host (empty when unknown).</summary>
    public string Address { get; init; } = "";

    /// <summary>The host name (empty when unknown).</summary>
    public string Name { get; init; } = "";

    /// <summary>The host's IANA time zone (empty when unknown).</summary>
    public string TimeZone { get; init; } = "";

    /// <summary>True when the NVIDIA container runtime was found, false when it was not, null when unknown (no warning then).</summary>
    public bool? Gpu { get; init; }

    /// <summary>Free disk space in GB (null when unknown).</summary>
    public int? FreeDiskGb { get; init; }

    /// <summary>Memory in GB (null when unknown).</summary>
    public int? MemoryGb { get; init; }

    /// <summary>TCP ports that something on the host listens on.</summary>
    public IReadOnlyList<int> UsedPorts { get; init; } = [];

    /// <summary>The Docker networks of the host (to join the one a reverse proxy is in).</summary>
    public IReadOnlyList<DockerNetwork> Networks { get; init; } = [];

    /// <summary>
    /// The primary group of the host user (<c>--host-gid</c>): the group of <c>config/</c> with the config editor, so the host user
    /// and Marshal (which gets it as an added group) can both edit the files. Null for an install as root or when unknown.
    /// </summary>
    public int? Gid { get; init; }

    /// <summary>The subnet <c>install.sh</c> picked for Marshal's compose network.</summary>
    public string Subnet { get; init; } = DefaultSubnet;

    /// <summary>The options by name (without <c>--</c>) that carry host facts.</summary>
    public static readonly IReadOnlyList<string> OptionNames =
        ["host-address", "host-name", "host-timezone", "gpu", "free-disk", "memory", "used-ports", "networks", "network-subnet", "host-gid"];

    /// <summary>Reads the options; a wrong value fails naming its option.</summary>
    public static Result<HostFacts> Parse(IReadOnlyDictionary<string, string> options)
    {
        string Value(string name) => options.GetValueOrDefault(name, "").Trim();
        Result<HostFacts> Fail(string name, string expected) => Result.Failure<HostFacts>(new Error("setup.usage", $"--{name} {expected}", ErrorType.Validation));

        string address = Value("host-address");
        if (address.Length > 0 && !(IPAddress.TryParse(address, out IPAddress? parsed) && parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
            return Fail("host-address", "needs an IPv4 address.");

        bool? gpu = null;
        string gpuText = Value("gpu").ToLowerInvariant();
        if (gpuText.Length > 0)
        {
            switch (gpuText)
            {
                case "yes" or "true" or "y" or "1":
                    gpu = true;
                    break;
                case "no" or "false" or "n" or "0":
                    gpu = false;
                    break;
                default:
                    return Fail("gpu", "needs yes or no.");
            }
        }

        int? disk = null;
        if (Value("free-disk").Length > 0)
        {
            if (!int.TryParse(Value("free-disk"), NumberStyles.None, CultureInfo.InvariantCulture, out int gigabytes))
                return Fail("free-disk", "needs the free disk space in GB.");
            disk = gigabytes;
        }

        int? memory = null;
        if (Value("memory").Length > 0)
        {
            if (!int.TryParse(Value("memory"), NumberStyles.None, CultureInfo.InvariantCulture, out int gigabytes))
                return Fail("memory", "needs the memory in GB.");
            memory = gigabytes;
        }

        var ports = new List<int>();
        foreach (string entry in Value("used-ports").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(entry, NumberStyles.None, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
                return Fail("used-ports", "needs port numbers separated by commas.");
            ports.Add(port);
        }

        var networks = new List<DockerNetwork>();
        foreach (string entry in Value("networks").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] parts = entry.Split('=', 2);
            if (parts.Length != 2 || parts[0].Length == 0 || !IsSubnet(parts[1], 0, 32))
                return Fail("networks", "needs name=subnet entries separated by commas, for example proxy=172.20.0.0/16.");
            networks.Add(new DockerNetwork(parts[0], parts[1]));
        }

        string subnet = Value("network-subnet");
        if (subnet.Length > 0 && !IsSubnet(subnet, 16, 29))
            return Fail("network-subnet", "needs an IPv4 subnet from /16 to /29, for example 172.29.77.0/24.");

        int? gid = null;
        if (Value("host-gid").Length > 0)
        {
            if (!int.TryParse(Value("host-gid"), NumberStyles.None, CultureInfo.InvariantCulture, out int group))
                return Fail("host-gid", "needs a group id.");
            gid = group;
        }

        return new HostFacts
        {
            Gid = gid,
            Address = address,
            Name = Value("host-name"),
            TimeZone = Value("host-timezone"),
            Gpu = gpu,
            FreeDiskGb = disk,
            MemoryGb = memory,
            UsedPorts = ports,
            Networks = networks,
            Subnet = subnet.Length > 0 ? subnet : DefaultSubnet,
        };
    }

    /// <summary>The gateway Docker gives a network: its first address.</summary>
    public static string Gateway(string subnet) => Offset(subnet, 1);

    /// <summary>
    /// The part of the network Docker hands out dynamic addresses from (<c>ip_range</c>): the lower half. Marshal starts before
    /// Caddy, so a fixed address must lie outside it, or Marshal usually takes it first.
    /// </summary>
    public static string DynamicRange(string subnet)
    {
        string[] parts = subnet.Split('/');
        return $"{parts[0]}/{int.Parse(parts[1], CultureInfo.InvariantCulture) + 1}";
    }

    /// <summary>The fixed address of the bundled proxy: the first usable address of the upper half, outside <see cref="DynamicRange"/>.</summary>
    public static string ProxyAddress(string subnet)
    {
        int prefix = int.Parse(subnet.Split('/')[1], CultureInfo.InvariantCulture);
        return Offset(subnet, (1L << (31 - prefix)) + 1);
    }

    private static string Offset(string subnet, long offset)
    {
        byte[] bytes = IPAddress.Parse(subnet.Split('/')[0]).GetAddressBytes();
        uint value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]) + (uint)offset;
        return new IPAddress([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]).ToString();
    }

    // An IPv4 network in CIDR form whose address is the start of the network.
    private static bool IsSubnet(string text, int minimumPrefix, int maximumPrefix)
    {
        string[] parts = text.Split('/');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out IPAddress? address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int prefix) || prefix < minimumPrefix || prefix > maximumPrefix)
        {
            return false;
        }

        byte[] bytes = address.GetAddressBytes();
        uint value = (uint)(bytes[0] << 24 | bytes[1] << 16 | bytes[2] << 8 | bytes[3]);
        uint hostBits = prefix == 32 ? 0 : uint.MaxValue >> prefix;
        return (value & hostBits) == 0;
    }
}
