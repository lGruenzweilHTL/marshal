using System.Collections;
using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Testing;
using Microsoft.Extensions.Configuration;
using YamlDotNet.RepresentationModel;

namespace Marshal.Api.Tests.Cli.Setup;

/// <summary>The files of the three ways to reach Marshal, from the answers of the wizard to the text of compose.yaml.</summary>
public sealed class SetupReachRenderTests
{
    private static readonly HostFacts _host = new()
    {
        Address = "10.0.0.35",
        Name = "claude-dev",
        Subnet = "172.29.77.0/24",
        Networks = [new DockerNetwork("proxy", "172.20.0.0/16")],
    };

    private sealed record Result(Dictionary<string, SetupFile> Files, IConfiguration Config, YamlMappingNode Compose);

    private static Result Install(ScriptedSetupPrompter prompter, HostFacts? host = null, Func<SetupDraft, SetupDraft>? adjust = null)
    {
        SetupDraft draft = new SetupWizard(prompter, host: host ?? _host).Run();
        draft = adjust?.Invoke(draft) ?? draft;
        Result<IReadOnlyList<SetupFile>> files = new SetupRenderer(new YamlTextPatcher(), Path.Combine(AppContext.BaseDirectory, "config.example")).Render(draft, "1.2.3", null);
        Assert.True(files.IsSuccess, files.IsFailure ? files.Error.Message : "");
        var byPath = files.Value.ToDictionary(file => file.Path);
        var stream = new YamlStream();
        stream.Load(new StringReader(byPath["compose.yaml"].Content));
        var compose = (YamlMappingNode)stream.Documents[0].RootNode;
        return new Result(byPath, MarshalConfiguration.FromText(byPath["config/marshal.yaml"].Content, new Hashtable()), compose);
    }

    private static YamlMappingNode Map(YamlNode node, string key) => (YamlMappingNode)((YamlMappingNode)node)[key];

    private static List<string> Texts(YamlNode? node) => node is YamlSequenceNode sequence ? [.. sequence.Children.Select(child => ((YamlScalarNode)child).Value!)] : [];

    private static YamlNode? Child(YamlNode node, string key) => ((YamlMappingNode)node).Children.TryGetValue(key, out YamlNode? value) ? value : null;

    private static ScriptedSetupPrompter Domain() => new ScriptedSetupPrompter().Script("reach", "domain").Script("publicDomain", "marshal.example.com");

    private static ScriptedSetupPrompter ProxyOnHost() => new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "marshal.example.com").Script("proxyLocation", "host");

    private static ScriptedSetupPrompter ProxyInContainer() => new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "marshal.example.com").Script("proxyLocation", "container").Script("proxyNetwork", "proxy");

    private static ScriptedSetupPrompter ProxyOnMachine() => new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "marshal.example.com").Script("proxyLocation", "machine").Script("proxyAddress", "10.0.0.5");

    public static TheoryData<string> Ways => new() { "lan", "domain", "host", "container", "machine" };

    private static ScriptedSetupPrompter For(string way) => way switch
    {
        "domain" => Domain(),
        "host" => ProxyOnHost(),
        "container" => ProxyInContainer(),
        "machine" => ProxyOnMachine(),
        _ => new ScriptedSetupPrompter(),
    };

    [Theory]
    [MemberData(nameof(Ways))]
    public void EveryWay_KeepsPortEightyEightyForClientsWithAToken_AndNeverMountsTheInstallFiles(string way)
    {
        Result result = Install(For(way));

        YamlMappingNode marshal = Map(Map(result.Compose, "services"), "marshal");
        Assert.Contains("8080:8080", Texts(Child(marshal, "ports")));
        List<string> volumes = Texts(Child(marshal, "volumes"));
        Assert.Equal(2, volumes.Count);
        Assert.StartsWith("./config:/config:", volumes[0], StringComparison.Ordinal);
        Assert.Equal("marshal-data:/data", volumes[1]);
        string text = result.Files["compose.yaml"].Content;
        Assert.DoesNotContain("./compose.yaml", text, StringComparison.Ordinal);
        Assert.DoesNotContain("update.sh", text.Replace("with ./update.sh", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain(":/run/secrets", text, StringComparison.Ordinal);
        Assert.NotEmpty(result.Config["notifications:publicUrl"]!);
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void EveryWay_PublishesTheChosenHttpPort_ForTheContainersPort8080(string way)
    {
        Result result = Install(For(way), _host with { UsedPorts = [8080] });

        YamlMappingNode marshal = Map(Map(result.Compose, "services"), "marshal");
        Assert.Contains("8081:8080", Texts(Child(marshal, "ports")));
        Assert.DoesNotContain("8080:8080", Texts(Child(marshal, "ports")));
        // Caddy reaches the container's port inside the network.
        if (way == "domain")
            Assert.Contains("reverse_proxy marshal:8080", result.Files["caddy/Caddyfile"].Content, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void EveryService_RotatesItsLogs(string way)
    {
        Result result = Install(For(way));

        YamlMappingNode services = Map(result.Compose, "services");
        Assert.NotEmpty(services.Children);
        foreach ((YamlNode name, YamlNode service) in services.Children)
        {
            YamlMappingNode logging = Map(service, "logging");
            Assert.Equal("json-file", ((YamlScalarNode)logging["driver"]).Value);
            YamlMappingNode options = Map(logging, "options");
            Assert.Equal(("10m", "3"), (((YamlScalarNode)options["max-size"]).Value, ((YamlScalarNode)options["max-file"]).Value));
            Assert.NotNull(name);
        }
    }

    [Fact]
    public void Lan_PublishesTheHttpsPortAndEnablesTheCertificate()
    {
        Result result = Install(new ScriptedSetupPrompter().Script("httpsPort", "8444"));

        YamlMappingNode marshal = Map(Map(result.Compose, "services"), "marshal");
        Assert.Equal(["8080:8080", "8444:8443"], Texts(Child(marshal, "ports")));
        Assert.Null(Child(result.Compose, "networks"));
        Assert.DoesNotContain("caddy", Map(result.Compose, "services").Children.Keys.Select(key => ((YamlScalarNode)key).Value));
        Assert.Equal("True", result.Config["http:localCertificate:enabled"], ignoreCase: true);
        Assert.Equal(["10.0.0.35", "claude-dev", "localhost"], new[] { 0, 1, 2 }.Select(index => result.Config[$"http:localCertificate:names:{index}"]));
        Assert.Equal("8443", result.Config["http:localCertificate:port"]);
        Assert.Equal("https://10.0.0.35:8444/", result.Config["notifications:publicUrl"]);
        Assert.Null(result.Config["http:trustedProxies:0"]);
        Assert.Null(result.Config["auth:providers:0:serverDomain"]);
    }

    [Fact]
    public void Domain_AddsCaddyWithPersistentVolumes_AFixedAddress_AndTrustsOnlyThatAddress()
    {
        Result result = Install(Domain());

        YamlMappingNode services = Map(result.Compose, "services");
        YamlMappingNode caddy = Map(services, "caddy");
        Assert.StartsWith("caddy:", ((YamlScalarNode)caddy["image"]).Value, StringComparison.Ordinal);
        Assert.Equal(["80:80", "443:443", "443:443/udp"], Texts(Child(caddy, "ports")));
        Assert.Equal(["./caddy:/etc/caddy:ro", "caddy-data:/data", "caddy-config:/config"], Texts(Child(caddy, "volumes")));
        Assert.Equal("172.29.77.129", ((YamlScalarNode)Map(Map(caddy, "networks"), "default")["ipv4_address"]).Value);
        YamlMappingNode network = Map(Map(result.Compose, "networks"), "default");
        YamlNode pool = ((YamlSequenceNode)Map(network, "ipam")["config"]).Children[0];
        Assert.Equal(("172.29.77.0/24", "172.29.77.1", "172.29.77.0/25"), (((YamlScalarNode)((YamlMappingNode)pool)["subnet"]).Value, ((YamlScalarNode)((YamlMappingNode)pool)["gateway"]).Value, ((YamlScalarNode)((YamlMappingNode)pool)["ip_range"]).Value));
        Assert.Contains("caddy-data", Map(result.Compose, "volumes").Children.Keys.Select(key => ((YamlScalarNode)key).Value));
        Assert.Contains("caddy-config", Map(result.Compose, "volumes").Children.Keys.Select(key => ((YamlScalarNode)key).Value));
        Assert.Equal("172.29.77.129", result.Config["http:trustedProxies:0"]);
        Assert.Null(result.Config["http:trustedProxies:1"]);
        Assert.Equal("https://marshal.example.com/", result.Config["notifications:publicUrl"]);
        Assert.Equal("marshal.example.com", result.Config["auth:providers:0:serverDomain"]);
        Assert.Null(result.Config["http:localCertificate:enabled"]);
        Assert.Equal(["8080:8080"], Texts(Child(Map(services, "marshal"), "ports")));
    }

    [Fact]
    public void Domain_WritesTheCaddyfile()
    {
        Result result = Install(Domain());

        SetupFile caddyfile = result.Files["caddy/Caddyfile"];
        Assert.Contains("marshal.example.com {", caddyfile.Content, StringComparison.Ordinal);
        Assert.Contains("reverse_proxy marshal:8080", caddyfile.Content, StringComparison.Ordinal);
        Assert.Equal(SetupFileOwner.Operator, caddyfile.Owner);
    }

    [Theory]
    [InlineData("lan")]
    [InlineData("host")]
    [InlineData("container")]
    [InlineData("machine")]
    public void NoCaddyfile_WithoutTheBundledProxy(string way)
    {
        Assert.DoesNotContain(Install(For(way)).Files.Keys, path => path.StartsWith("caddy/", StringComparison.Ordinal));
    }

    [Fact]
    public void ProxyOnThisHost_PinsTheNetworkAndTrustsItsGateway()
    {
        Result result = Install(ProxyOnHost());

        YamlNode pool = ((YamlSequenceNode)Map(Map(Map(result.Compose, "networks"), "default"), "ipam")["config"]).Children[0];
        Assert.Equal("172.29.77.0/24", ((YamlScalarNode)((YamlMappingNode)pool)["subnet"]).Value);
        Assert.Equal("172.29.77.1", result.Config["http:trustedProxies:0"]);
        Assert.Null(result.Config["http:trustedProxies:1"]);
        Assert.DoesNotContain("caddy", Map(result.Compose, "services").Children.Keys.Select(key => ((YamlScalarNode)key).Value));
        Assert.Equal("https://marshal.example.com/", result.Config["notifications:publicUrl"]);
    }

    [Fact]
    public void ProxyInAContainer_JoinsTheExternalNetworkAndTrustsItsSubnet()
    {
        Result result = Install(ProxyInContainer());

        YamlMappingNode marshal = Map(Map(result.Compose, "services"), "marshal");
        Assert.Equal(["default", "proxy"], Texts(marshal["networks"]).Order());
        YamlMappingNode external = Map(Map(result.Compose, "networks"), "proxy");
        Assert.Equal("true", ((YamlScalarNode)external["external"]).Value);
        Assert.Equal("proxy", ((YamlScalarNode)external["name"]).Value);
        Assert.Equal("172.20.0.0/16", result.Config["http:trustedProxies:0"]);
    }

    [Fact]
    public void ProxyOnAnotherMachine_TrustsItsAddress_WithoutNetworkChanges()
    {
        Result result = Install(ProxyOnMachine());

        Assert.Null(Child(result.Compose, "networks"));
        Assert.Equal("10.0.0.5", result.Config["http:trustedProxies:0"]);
    }

    [Fact]
    public void ProxyUrlWithAPath_SetsThePathBase()
    {
        Result result = Install(new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "https://home.example.com/marshal/").Script("proxyLocation", "machine").Script("proxyAddress", "10.0.0.5"));

        Assert.Equal("/marshal", result.Config["http:pathBase"]);
        Assert.Equal("https://home.example.com/marshal/", result.Config["notifications:publicUrl"]);
    }

    [Fact]
    public void AnAddressOfTheHost_MapsTheHostNameInCompose()
    {
        Result with = Install(new ScriptedSetupPrompter().Script("haUrl", "http://localhost:8123").Script("ha_token", "t"));
        Result without = Install(new ScriptedSetupPrompter());

        Assert.Equal(["host.docker.internal:host-gateway"], Texts(Child(Map(Map(with.Compose, "services"), "marshal"), "extra_hosts")));
        Assert.Null(Child(Map(Map(without.Compose, "services"), "marshal"), "extra_hosts"));
    }

    [Fact]
    public void TimeZone_FromTheHost_IsWritten()
    {
        Result result = Install(new ScriptedSetupPrompter(), _host with { TimeZone = "America/New_York" });

        Assert.Equal("America/New_York", result.Config["instance:timeZone"]);
    }

    [Fact]
    public void SsoWithADomain_IsAddedNextToTheLocalLogin()
    {
        Result result = Install(Domain().Script("services", "sso").Script("oidcAuthority", "https://auth.example.com/").Script("oidc_client", "s"));

        Assert.Equal("local", result.Config["auth:providers:0:type"]);
        Assert.Equal("marshal.example.com", result.Config["auth:providers:0:serverDomain"]);
        Assert.Equal("oidc", result.Config["auth:providers:1:type"]);
        Assert.Equal("oidc_client", result.Config["auth:providers:1:clientCredentialSecret"]);
        Assert.Equal("admin", result.Config["auth:providers:1:roleMappings:marshal-admins"]);
    }
}
