using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Integrations.FreshRss.Tests.Extraction;

public sealed class PublicAddressTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("[::1]")]
    [InlineData("0.0.0.0")]
    [InlineData("[::ffff:127.0.0.1]")]
    public async Task RegisteredFetcher_LinkIntoThisHost_NeverConnects(string host)
    {
        using var listener = new TcpListener(IPAddress.IPv6Any, 0);
        listener.Server.DualMode = true;
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await using ServiceProvider services = new ServiceCollection().AddMarshalFreshRss(new ConfigurationBuilder().Build()).BuildServiceProvider();
        using HttpClient http = services.GetRequiredService<IHttpClientFactory>().CreateClient(SmartReaderExtractor.HttpClientName);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(3));

        Exception? failure = await Record.ExceptionAsync(() => http.GetAsync(new Uri($"http://{host}:{port}/a"), limit.Token));

        Assert.IsType<HttpRequestException>(failure);
        Assert.False(listener.Pending());
    }

    [Theory]
    [InlineData("10.0.0.35")]
    [InlineData("127.1.2.3")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("100.127.255.255")]
    [InlineData("192.0.0.8")]
    [InlineData("198.18.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456::1")]
    [InlineData("ff02::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::ffff:100.64.0.1")]
    [InlineData("64:ff9b::c0a8:101")]
    [InlineData("2002:0a00:0001::1")]
    public void IsPublic_NonPublicAddress_False(string address) => Assert.False(PublicAddresses.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("93.184.215.14")]
    [InlineData("100.128.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:1.1.1.1")]
    [InlineData("64:ff9b::101:101")]
    public void IsPublic_PublicAddress_True(string address) => Assert.True(PublicAddresses.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("192.168.1.1")]
    [InlineData("127.0.0.1")]
    [InlineData("1.1.1.1", "10.0.0.1")]
    public async Task NameResolvingToAPrivateAddress_IsRefused(params string[] resolved)
    {
        using var http = new HttpClient(PublicAddresses.CreateHandler((_, _) => Task.FromResult(resolved.Select(IPAddress.Parse).ToArray())));

        HttpRequestException failure = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(new Uri("http://feeds.example/a"), Ct));

        Assert.Contains("public address", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RedirectToARefusedAddress_NeverConnects()
    {
        // Stands for a public page: the only address this handler allows. 127.0.0.2 stands for the LAN.
        using var page = new TcpListener(IPAddress.Loopback, 0);
        using var lan = new TcpListener(IPAddress.Parse("127.0.0.2"), 0);
        page.Start();
        lan.Start();
        Task redirect = RedirectAsync(page, $"http://127.0.0.2:{((IPEndPoint)lan.LocalEndpoint).Port}/secret");
        using var http = new HttpClient(PublicAddresses.CreateHandler(allows: address => address.Equals(IPAddress.Loopback)));

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(new Uri($"http://127.0.0.1:{((IPEndPoint)page.LocalEndpoint).Port}/a"), Ct));

        await redirect;
        Assert.False(lan.Pending());
    }

    private static async Task RedirectAsync(TcpListener listener, string location)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync(Ct);
        NetworkStream stream = client.GetStream();
        await stream.ReadAtLeastAsync(new byte[4096], 1, cancellationToken: Ct);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), Ct);
    }
}
