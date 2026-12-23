using System.Collections;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Hosting;
using Marshal.Api.Tls;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Tls;

/// <summary>Real Kestrel listeners: no test server, so the certificate selector and the second listener are really used.</summary>
public sealed class LocalHttpsHostTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("marshal-https-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public async Task Enabled_ServesHttpsWithItsOwnCertificateAndKeepsPlainHttp()
    {
        int port = FreePort();
        await using WebApplication app = await StartAsync(Environment(port));
        ILocalCertificateSource source = app.Services.GetRequiredService<ILocalCertificateSource>();

        using HttpClient https = ClientTrusting(source.RootPem);
        HttpResponseMessage secure = await https.GetAsync($"https://127.0.0.1:{port}/health", Ct);
        Assert.True(secure.IsSuccessStatusCode || secure.StatusCode == HttpStatusCode.ServiceUnavailable, secure.StatusCode.ToString());
        Assert.Equal(["http://127.0.0.1", "https://0.0.0.0"], app.Urls.Select(url => url[..url.LastIndexOf(':')]).Order(StringComparer.Ordinal));

        string plain = app.Urls.Single(url => url.StartsWith("http://", StringComparison.Ordinal));
        using var http = new HttpClient();
        HttpResponseMessage insecure = await http.GetAsync($"{plain}/health", Ct);
        Assert.True(insecure.IsSuccessStatusCode || insecure.StatusCode == HttpStatusCode.ServiceUnavailable, insecure.StatusCode.ToString());
    }

    [Fact]
    public async Task Enabled_AClientThatDoesNotTrustTheRoot_RefusesTheCertificate()
    {
        int port = FreePort();
        await using WebApplication app = await StartAsync(Environment(port));

        using var untrusting = new HttpClient();
        await Assert.ThrowsAsync<HttpRequestException>(() => untrusting.GetAsync($"https://127.0.0.1:{port}/health", Ct));
    }

    [Fact]
    public async Task Enabled_ACertificateSwap_IsServedToNewConnectionsWithoutARestart()
    {
        int port = FreePort();
        await using WebApplication app = await StartAsync(Environment(port));
        var store = (LocalCertificateStore)app.Services.GetRequiredService<ILocalCertificateSource>();
        string before = await ServedThumbprintAsync(port);

        // A renewal replaces the file and swaps the certificate; here a damaged file takes the same path.
        File.WriteAllText(Path.Combine(root, "data", "tls", "server.pem"), "damaged");
        store.Ensure();
        string after = await ServedThumbprintAsync(port);

        Assert.NotEqual(before, after);
        Assert.Equal(store.Current.Thumbprint, after);
    }

    [Fact]
    public async Task LiveEvents_NothingHappens_TheStreamOpensAtOnce()
    {
        // Kestrel holds the headers back until the first write; the test server does not, so this needs a real listener.
        await using WebApplication app = await StartAsync(Environment(null));
        using var http = new HttpClient { DefaultRequestHeaders = { Authorization = new("Bearer", await TokenAsync(app, ApiScopes.TasksRead)) } };
        using var soon = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        soon.CancelAfter(TimeSpan.FromSeconds(15)); // well before the first ping after 25 seconds

        using HttpResponseMessage stream = await http.GetAsync($"{app.Urls.Single()}/api/v1/events?topics=tasks", HttpCompletionOption.ResponseHeadersRead, soon.Token);

        Assert.Equal("text/event-stream", stream.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Disabled_ChangesNothing_OnlyThePlainListenerAndNoTlsFolder()
    {
        await using WebApplication app = await StartAsync(Environment(null));

        Assert.All(app.Urls, url => Assert.StartsWith("http://", url, StringComparison.Ordinal));
        Assert.Single(app.Urls);
        Assert.Null(app.Services.GetService<ILocalCertificateSource>());
        Assert.False(Directory.Exists(Path.Combine(root, "data", "tls")));
    }

    [Fact]
    public async Task Enabled_HttpsPortInUse_FailsTheStartLikeAnyOtherTakenPort()
    {
        using var occupied = new TcpListener(IPAddress.Any, 0);
        occupied.Start();
        int port = ((IPEndPoint)occupied.LocalEndpoint).Port;
        var report = new StringWriter();

        int exit = await MarshalHost.RunAsync([], Environment(port), report);

        Assert.Equal(1, exit);
        Assert.StartsWith("marshal: startup failed: ", report.ToString(), StringComparison.Ordinal);
        Assert.Contains(port.ToString(System.Globalization.CultureInfo.InvariantCulture), report.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Enabled_WithoutNames_FailsTheStartNamingTheKey()
    {
        Hashtable environment = Environment(FreePort());
        environment.Remove("MARSHAL__Http__LocalCertificate__Names__0");
        var report = new StringWriter();

        int exit = await MarshalHost.RunAsync([], environment, report);

        Assert.Equal(1, exit);
        Assert.Contains("http.localCertificate.names", report.ToString(), StringComparison.Ordinal);
    }

    private static async Task<WebApplication> StartAsync(Hashtable environment)
    {
        WebApplication app = MarshalApp.Create([], environment);
        ConfigurationStage.Ensure(app, environment);
        await app.StartAsync(Ct);
        return app;
    }

    private static async Task<string> TokenAsync(WebApplication app, string scope)
    {
        using IServiceScope services = app.Services.CreateScope();
        OwnerId owner = await services.ServiceProvider.GetRequiredService<IInstanceOwner>().GetAsync(Ct);
        using (services.ServiceProvider.GetRequiredService<IExecutionContextAccessor>().Use(new MarshalExecutionContext { OwnerId = owner, Source = SessionSource.Api }))
            return (await services.ServiceProvider.GetRequiredService<IApiTokenService>().CreateAsync("test", [scope], null, Ct)).Value.Plaintext;
    }

    private static async Task<string> ServedThumbprintAsync(int port)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, port, Ct);
        string? thumbprint = null;
        using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false, (_, certificate, _, _) =>
        {
            thumbprint = new X509Certificate2(certificate!).Thumbprint;
            return certificate is not null;
        });
        await ssl.AuthenticateAsClientAsync("127.0.0.1");
        return thumbprint!;
    }

    private static HttpClient ClientTrusting(string rootPem)
    {
        using var rootCertificate = X509Certificate2.CreateFromPem(rootPem);
        byte[] raw = rootCertificate.RawData;
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, _, _) =>
            {
                using var chain = new X509Chain();
                chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                chain.ChainPolicy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificate(raw));
                chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                return chain.Build(certificate!);
            },
        };
        return new HttpClient(handler);
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private Hashtable Environment(int? httpsPort)
    {
        string config = Directory.CreateDirectory(Path.Combine(root, "config")).FullName;
        var environment = new Hashtable
        {
            ["MARSHAL__Paths__Config"] = config,
            ["MARSHAL__Paths__Data"] = Path.Combine(root, "data"),
            ["MARSHAL__Paths__Secrets"] = Directory.CreateDirectory(Path.Combine(root, "secrets")).FullName,
            ["MARSHAL__Http__Urls"] = "http://127.0.0.1:0",
            ["MARSHAL__Models__Fast__Tier"] = "fast",
            ["MARSHAL__Models__Fast__Provider"] = "ollama",
            ["MARSHAL__Models__Fast__Model"] = "qwen3",
            ["MARSHAL__Models__Standard__Tier"] = "standard",
            ["MARSHAL__Models__Standard__Provider"] = "ollama",
            ["MARSHAL__Models__Standard__Model"] = "qwen3",
            ["MARSHAL__Embedding__Provider"] = "ollama",
            ["MARSHAL__Embedding__Model"] = "bge-m3",
            ["MARSHAL__Instance__TimeZone"] = "Europe/Vienna",
        };
        if (httpsPort is { } port)
        {
            environment["MARSHAL__Http__LocalCertificate__Enabled"] = "true";
            environment["MARSHAL__Http__LocalCertificate__Names__0"] = "127.0.0.1";
            environment["MARSHAL__Http__LocalCertificate__Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return environment;
    }
}
