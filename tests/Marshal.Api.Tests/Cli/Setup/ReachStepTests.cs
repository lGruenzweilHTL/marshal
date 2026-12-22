using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup;
using Marshal.Testing;

namespace Marshal.Api.Tests.Cli.Setup;

public sealed class ReachStepTests
{
    private static readonly HostFacts _host = new()
    {
        Address = "10.0.0.35",
        Name = "claude-dev",
        TimeZone = "Europe/Vienna",
        Subnet = "172.29.77.0/24",
        Networks = [new DockerNetwork("proxy", "172.20.0.0/16"), new DockerNetwork("web", "172.21.0.0/24")],
    };

    private static SetupDraft Run(ScriptedSetupPrompter prompter, HostFacts? host = null) => new SetupWizard(prompter, host: host ?? _host).Run();

    [Fact]
    public void Lan_IsTheDefault_AndServesHttpsOnTheDetectedAddress()
    {
        var prompter = new ScriptedSetupPrompter();

        SetupDraft draft = Run(prompter);

        Assert.Equal(["reach", "hostAddress", "httpsPort"], prompter.Asked.SkipWhile(id => id != "reach").Take(3));
        Assert.Equal("10.0.0.35", prompter.Questions["hostAddress"].Default);
        Assert.Equal("lan", draft.Reach);
        Assert.True(draft.LocalCertificate);
        Assert.Equal(["10.0.0.35", "claude-dev", "localhost"], draft.LocalNames);
        Assert.Equal(8443, draft.HttpsPort);
        Assert.Equal("https://10.0.0.35:8443/", draft.PublicUrl);
        Assert.Empty(draft.TrustedProxies);
        Assert.Equal("", draft.CaddyDomain);
        Assert.Equal("", draft.ServerDomain);
    }

    [Fact]
    public void Lan_TheOperatorCanChangeTheAddress_AndLeaveItEmpty()
    {
        SetupDraft changed = Run(new ScriptedSetupPrompter().Script("hostAddress", "192.168.1.20"));
        Assert.Equal("https://192.168.1.20:8443/", changed.PublicUrl);
        Assert.Contains("192.168.1.20", changed.LocalNames);

        SetupDraft none = Run(new ScriptedSetupPrompter(), new HostFacts { Name = "box" });
        Assert.Equal(["box", "localhost"], none.LocalNames);
        Assert.Equal("https://box:8443/", none.PublicUrl);

        SetupDraft bare = Run(new ScriptedSetupPrompter(), new HostFacts());
        Assert.Equal(["localhost"], bare.LocalNames);
        Assert.Equal("https://localhost:8443/", bare.PublicUrl);
    }

    [Theory]
    [InlineData("my_box")]
    [InlineData("box.")]
    [InlineData("-box")]
    [InlineData("bo x")]
    [InlineData("büro")]
    public void Lan_AHostNameThatIsNoCertificateName_IsLeftOutWithANote(string name)
    {
        var prompter = new ScriptedSetupPrompter();

        SetupDraft draft = Run(prompter, _host with { Name = name });

        Assert.Equal(["10.0.0.35", "localhost"], draft.LocalNames);
        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Warning && note.Text.Contains(name, StringComparison.Ordinal) && note.Text.Contains("certificate", StringComparison.Ordinal));
        Assert.Equal("https://10.0.0.35:8443/", draft.PublicUrl);
    }

    [Fact]
    public void Lan_AnInvalidHostNameWithoutAnAddress_FallsBackToLocalhost()
    {
        SetupDraft draft = Run(new ScriptedSetupPrompter(), new HostFacts { Name = "my_box" });

        Assert.Equal(["localhost"], draft.LocalNames);
        Assert.Equal("https://localhost:8443/", draft.PublicUrl);
    }

    [Fact]
    public void Lan_AValidHostNameIsKeptWithoutANote()
    {
        var prompter = new ScriptedSetupPrompter();

        SetupDraft draft = Run(prompter);

        Assert.Contains("claude-dev", draft.LocalNames);
        Assert.DoesNotContain(prompter.Notes, note => note.Kind == SetupNoteKind.Warning);
    }

    [Fact]
    public void Lan_AnInvalidAddressIsRefused()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("hostAddress", "10.0.0.300", "10.0.0.36");

        SetupDraft draft = Run(prompter);

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error);
        Assert.Equal("10.0.0.36", draft.HostAddress);
    }

    [Fact]
    public void Lan_ATakenPort_IsRefusedAndAnotherOneIsSuggested()
    {
        HostFacts host = _host with { UsedPorts = [8443, 8444] };
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("httpsPort", "8443", "8080", "8445");

        SetupDraft draft = Run(prompter, host);

        Assert.Equal("8445", prompter.Questions["httpsPort"].Default);
        Assert.Equal(2, prompter.Notes.Count(note => note.Kind == SetupNoteKind.Error));
        Assert.Contains(prompter.Notes, note => note.Text.Contains("8443", StringComparison.Ordinal) && note.Text.Contains("in use", StringComparison.Ordinal));
        Assert.Equal(8445, draft.HttpsPort);
        // The public URL names the host port, not the container's.
        Assert.Equal("https://10.0.0.35:8445/", draft.PublicUrl);
    }

    [Fact]
    public void HttpPort_IsOnlyAskedWhen8080IsTaken_WithTheFirstFreePortAsTheDefault()
    {
        var free = new ScriptedSetupPrompter();
        Assert.Equal(8080, Run(free).HttpPort);
        Assert.DoesNotContain("httpPort", free.Asked);

        var taken = new ScriptedSetupPrompter();
        SetupDraft draft = Run(taken, _host with { UsedPorts = [8080, 8081] });

        Assert.Equal(["reach", "hostAddress", "httpPort", "httpsPort"], taken.Asked.SkipWhile(id => id != "reach").Take(4));
        Assert.Equal("8082", taken.Questions["httpPort"].Default);
        Assert.Equal(8082, draft.HttpPort);
        Assert.Contains(taken.Notes, note => note.Kind == SetupNoteKind.Info && note.Text.Contains("8082", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("8080", "in use")]
    [InlineData("0", "port number")]
    [InlineData("many", "port number")]
    public void HttpPort_ATakenOrWrongAnswerIsRefused(string answer, string reason)
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("httpPort", answer, "8090");

        SetupDraft draft = Run(prompter, _host with { UsedPorts = [8080] });

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error && note.Text.Contains(reason, StringComparison.Ordinal));
        Assert.Equal(8090, draft.HttpPort);
    }

    [Fact]
    public void HttpPort_TheHttpsPortMustDifferFromIt()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("httpPort", "8444").Script("httpsPort", "8444", "8445");

        SetupDraft draft = Run(prompter, _host with { UsedPorts = [8080] });

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error && note.Text.Contains("8444", StringComparison.Ordinal));
        Assert.Equal((8444, 8445), (draft.HttpPort, draft.HttpsPort));
    }

    [Fact]
    public void HttpPort_CannotBeThePortOfTheHttpsAddress()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("httpPort", "8443", "8090");

        SetupDraft draft = Run(prompter, _host with { UsedPorts = [8080] });

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error && note.Text.Contains("HTTPS port", StringComparison.Ordinal));
        Assert.Equal((8090, 8443), (draft.HttpPort, draft.HttpsPort));
    }

    [Fact]
    public void HttpPort_WithTheBundledProxy_CannotBeTheWebPorts()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "domain").Script("publicDomain", "marshal.example.com").Script("httpPort", "443", "8090");

        SetupDraft draft = Run(prompter, _host with { UsedPorts = [8080] });

        Assert.Equal(8090, draft.HttpPort);
        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error && note.Text.Contains("443", StringComparison.Ordinal));
    }

    [Fact]
    public void HttpPort_IsInTheReview_OnlyWhenItIsNot8080()
    {
        var plain = new ScriptedSetupPrompter();
        Run(plain);
        Assert.DoesNotContain(plain.Reviews[0], line => line.Label.Contains("HTTP port", StringComparison.Ordinal));

        var moved = new ScriptedSetupPrompter();
        Run(moved, _host with { UsedPorts = [8080] });
        Assert.Equal("8081", Assert.Single(moved.Reviews[0], line => line.Label.Contains("HTTP port", StringComparison.Ordinal)).Value);
    }

    [Fact]
    public void Lan_TheDefaultPortIsTheFirstFreeOne()
    {
        var prompter = new ScriptedSetupPrompter();

        SetupDraft draft = Run(prompter, _host with { UsedPorts = [8443, 8444] });

        Assert.Equal("8445", prompter.Questions["httpsPort"].Default);
        Assert.Equal(8445, draft.HttpsPort);
    }

    [Fact]
    public void Domain_AddsTheBundledProxyWithAFixedAddress_AndTrustsOnlyThatAddress()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "domain").Script("publicDomain", "marshal.example.com");

        SetupDraft draft = Run(prompter);

        Assert.Equal("marshal.example.com", draft.CaddyDomain);
        Assert.Equal("172.29.77.0/24", draft.PinnedSubnet);
        Assert.Equal("172.29.77.129", draft.CaddyAddress);
        Assert.Equal(["172.29.77.129"], draft.TrustedProxies);
        Assert.Equal("https://marshal.example.com/", draft.PublicUrl);
        Assert.Equal("marshal.example.com", draft.ServerDomain);
        Assert.False(draft.LocalCertificate);
        Assert.DoesNotContain("hostAddress", prompter.Asked);
    }

    [Fact]
    public void Domain_AschemeOrPath_IsRefused()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "domain").Script("publicDomain", "https://marshal.example.com", "marshal.example.com");

        Run(prompter);

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error);
    }

    [Fact]
    public void Domain_WithPortsEightyOrFourFourThreeTaken_WarnsAndOffersToGoBack()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "domain", "lan").Script("publicDomain", "marshal.example.com", "<").Script("ports", "back");

        SetupDraft draft = Run(prompter, _host with { UsedPorts = [443] });

        (string id, string text, bool canRetry) = Assert.Single(prompter.Warnings);
        Assert.Equal("ports", id);
        Assert.Contains("443", text, StringComparison.Ordinal);
        Assert.False(canRetry);
        Assert.Equal("lan", draft.Reach);
    }

    [Fact]
    public void ProxyOnThisHost_TrustsTheGatewayOfThePinnedNetwork()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "marshal.example.com").Script("proxyLocation", "host");

        SetupDraft draft = Run(prompter);

        Assert.Equal("172.29.77.0/24", draft.PinnedSubnet);
        Assert.Equal(["172.29.77.1"], draft.TrustedProxies);
        Assert.Equal("", draft.CaddyDomain);
        Assert.Equal("https://marshal.example.com/", draft.PublicUrl);
        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Warning && note.Text.Contains("Caddy", StringComparison.Ordinal));
    }

    [Fact]
    public void ProxyInAContainer_JoinsItsNetworkAndTrustsItsSubnet()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "marshal.example.com").Script("proxyLocation", "container").Script("proxyNetwork", "proxy");

        SetupDraft draft = Run(prompter);

        Assert.Equal("proxy", draft.ExternalNetwork);
        Assert.Equal(["172.20.0.0/16"], draft.TrustedProxies);
        Assert.Equal("", draft.PinnedSubnet);
        Assert.Equal(["proxy", "web"], prompter.Questions["proxyNetwork"].Choices!.Select(choice => choice.Value));
    }

    [Fact]
    public void ProxyInAContainer_UnknownNetwork_AsksForItsSubnet()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "marshal.example.com")
            .Script("proxyLocation", "container").Script("proxyNetwork", "traefik").Script("proxySubnet", "172.30.0.0/24");

        SetupDraft draft = Run(prompter);

        Assert.Equal("traefik", draft.ExternalNetwork);
        Assert.Equal(["172.30.0.0/24"], draft.TrustedProxies);
    }

    [Fact]
    public void ProxyOnAnotherMachine_TrustsTheGivenAddresses_AndRefusesAnInvalidOne()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "marshal.example.com")
            .Script("proxyLocation", "machine").Script("proxyAddress", "10.0.0.300", "10.0.0.5, 10.1.0.0/16");

        SetupDraft draft = Run(prompter);

        Assert.Contains(prompter.Notes, note => note.Kind == SetupNoteKind.Error && note.Text.Contains("10.0.0.300", StringComparison.Ordinal));
        Assert.Equal(["10.0.0.5", "10.1.0.0/16"], draft.TrustedProxies);
        Assert.Equal("", draft.PinnedSubnet);
    }

    [Fact]
    public void Proxy_AcceptsAUrlWithAPath_AndSetsTheBasePath()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "https://home.example.com/marshal/")
            .Script("proxyLocation", "machine").Script("proxyAddress", "10.0.0.5");

        SetupDraft draft = Run(prompter);

        Assert.Equal("https://home.example.com/marshal/", draft.PublicUrl);
        Assert.Equal("/marshal", draft.PathBase);
        Assert.Equal("home.example.com", draft.ServerDomain);
    }

    [Fact]
    public void ChangingTheWayAnswer_DropsTheAnswersOfTheOtherWays()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter()
            .Script("reach", "proxy", "lan").Script("publicDomain", "marshal.example.com").Script("proxyLocation", "machine").Script("proxyAddress", "10.0.0.5")
            .Script("review", "reach", "");

        SetupDraft draft = Run(prompter);

        Assert.Equal("lan", draft.Reach);
        Assert.Equal("", draft.PublicDomain);
        Assert.Equal("", draft.ProxyAddress);
        Assert.Empty(draft.TrustedProxies);
        Assert.Equal("", draft.ServerDomain);
        Assert.Equal("", draft.PathBase);
        Assert.Equal("https://10.0.0.35:8443/", draft.PublicUrl);
    }

    [Fact]
    public void Back_FromTheProxyAddress_ReturnsToTheLocation()
    {
        ScriptedSetupPrompter prompter = new ScriptedSetupPrompter().Script("reach", "proxy").Script("publicDomain", "marshal.example.com")
            .Script("proxyLocation", "machine", "host").Script("proxyAddress", "<");

        SetupDraft draft = Run(prompter);

        Assert.Equal(["proxyLocation", "proxyAddress", "proxyLocation"], prompter.Asked.SkipWhile(id => id != "proxyLocation").Take(3));
        Assert.Equal(["172.29.77.1"], draft.TrustedProxies);
    }

    [Fact]
    public void TheHostFactsThatTheInstallerPasses_AreUsed()
    {
        SetupDraft draft = Run(new ScriptedSetupPrompter());

        Assert.Equal("Europe/Vienna", draft.HostTimeZone);
    }
}
