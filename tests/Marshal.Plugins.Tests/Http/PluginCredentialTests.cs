using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Http;
using Marshal.Plugins.Tests.Scripting;

namespace Marshal.Plugins.Tests.Http;

public sealed class PluginCredentialTests
{
    private const string Secret = "geheim-123";

    private static PluginAuth Header(string name = "Authorization", string format = "Bearer {secret}") => new(PluginAuthType.Header, name, format);

    private static readonly PluginAuth _query = new(PluginAuthType.Query, "apikey", "{secret}");

    [Fact]
    public async Task Header_BuiltFromSettingsAndTrimmedSecret()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url)
        {
            Auth = Header(format: "PVEAPIToken={settings.tokenId}={secret}"),
            Settings = new() { ["tokenId"] = JsonSerializer.SerializeToElement("marshal@pve!{secret}") },
        };
        http.Secrets.Values["shade_token"] = $" {Secret}\n";

        Assert.True((await http.GetAsync("x")).IsSuccess);

        Assert.Equal($"PVEAPIToken=marshal@pve!{{secret}}={Secret}", Assert.Single(server.Requests).Headers["Authorization"]);
    }

    [Fact]
    public async Task Basic_UserAndSecret()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = new PluginAuth(PluginAuthType.Basic, null, ""), Username = "jürgen" };

        await http.GetAsync("x");

        Assert.Equal($"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes($"jürgen:{Secret}"))}", Assert.Single(server.Requests).Headers["Authorization"]);
    }

    [Fact]
    public async Task Query_AddedAndEscaped()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = _query };
        http.Secrets.Values["shade_token"] = "a&b=c";

        await http.GetAsync("x", ("page", "1"));

        Assert.Equal("/x?page=1&apikey=a%26b%3Dc", Assert.Single(server.Requests).Target);
    }

    [Theory]
    [InlineData("x", "apikey")]
    [InlineData("x", "APIKEY")]
    [InlineData("x?apikey=1", "page")]
    [InlineData("x?a=1&api%6Bey=1", "page")]
    public async Task ScriptSetsTheKeyParameter_Refused(string path, string parameter)
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = _query };

        Assert.Equal("plugin.request_refused", (await http.GetAsync(path, (parameter, "1"))).Error.Code);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task ReplacedSecret_UsedByTheNextRequest()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = Header() };

        await http.GetAsync("x");
        http.Secrets.Values["shade_token"] = "new";
        await http.GetAsync("x");

        Assert.Equal([$"Bearer {Secret}", "Bearer new"], server.Requests.Select(request => request.Headers["Authorization"]));
    }

    [Fact]
    public async Task MissingSecret_EndsTheCallAndNamesIt()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = Header() };
        http.Secrets.Values.Clear();

        Result<string> result = await new ScriptRunner { RealHttp = http.Open() }.RunAsync("try { marshal.http.get('api', 'x'); } catch (e) { return e.message; }");

        Assert.Equal("shades.unavailable", result.Error.Code);
        Assert.Contains("'shade_token'", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task SecretStoreBroken_NotReportedAsNotSet()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = Header(), SecretStore = new BrokenSecretStore() };

        Result<PluginHttpResponse> result = await http.GetAsync("x");

        Assert.Equal("shades.unavailable", result.Error.Code);
        Assert.DoesNotContain("is not set", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains("could not be read", result.Error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("decryption key", result.Error.Message, StringComparison.Ordinal);
        Assert.Contains(http.Log.Entries, line => line.Contains("decryption key", StringComparison.Ordinal));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task MissingSetting_FailsAtTheUseNamingIt()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = Header(format: "PVEAPIToken={settings.tokenId}={secret}") };

        Result<PluginHttpResponse> result = await http.GetAsync("x");

        Assert.Equal("shades.unavailable", result.Error.Code);
        Assert.Contains("'tokenId'", result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task UnsupportedAddress_UnavailableNotAnUnhandledException()
    {
        using var http = new HttpFixture(new Uri("ftp://localhost/")) { Auth = Header() };

        Result<PluginHttpResponse> result = await http.GetAsync("x");

        Assert.Equal(ErrorType.Unavailable, result.Error.Type);
    }

    [Fact]
    public async Task ConnectionRefused_MessageNamesTheKindOfFailure()
    {
        Uri url;
        await using (PluginServer server = await PluginServer.StartAsync())
            url = server.Url;
        using var http = new HttpFixture(url) { Auth = _query };

        Result<PluginHttpResponse> result = await http.GetAsync("x");

        Assert.Contains("ConnectionError", result.Error.Message, StringComparison.Ordinal);
    }

    private sealed class BrokenSecretStore : Marshal.Abstractions.Secrets.ISecretStore
    {
        public Task<Result<string>> GetAsync(Marshal.Abstractions.Secrets.SecretName name, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Failure<string>(new Error("secret.unreadable", "The decryption key is missing.", ErrorType.Failure)));

        public Task<Result<string>> GetForOwnerAsync(Marshal.Abstractions.Secrets.SecretName name, Marshal.Abstractions.Identity.OwnerId owner, CancellationToken cancellationToken) =>
            GetAsync(name, cancellationToken);
    }

    [Fact]
    public async Task SecretThatIsNoHeaderValue_FailsWithoutShowingIt()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = Header() };
        http.Secrets.Values["shade_token"] = $"{Secret}\r\nX-Other: 1";

        Result<PluginHttpResponse> result = await http.GetAsync("x");

        Assert.Equal("shades.unavailable", result.Error.Code);
        Assert.DoesNotContain(Secret, result.Error.Message, StringComparison.Ordinal);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Script_ReachesNeitherSecretNorItsName()
    {
        await using PluginServer server = await PluginServer.StartAsync();
        using var http = new HttpFixture(server.Url) { Auth = Header() };

        Result<string> result = await new ScriptRunner { RealHttp = http.Open() }.RunAsync("""
            const response = marshal.http.get('api', 'x');
            const seen = new Set();
            const texts = [];
            const visit = value => {
              if (typeof value === 'string') texts.push(value);
              if (value === null || (typeof value !== 'object' && typeof value !== 'function') || seen.has(value)) return;
              seen.add(value);
              for (const key of Object.getOwnPropertyNames(value)) {
                texts.push(key);
                const property = Object.getOwnPropertyDescriptor(value, key);
                visit(property.value);
              }
            };
            visit([marshal, args, response, response.text(), response.json(), globalThis]);
            return texts;
            """);

        Assert.True(result.IsSuccess);
        Assert.DoesNotContain(Secret, result.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("shade_token", result.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnreachableServer_NoValueInErrorAndLog()
    {
        Uri url;
        await using (PluginServer server = await PluginServer.StartAsync())
            url = server.Url;
        using var http = new HttpFixture(url) { Auth = _query };

        Result<PluginHttpResponse> result = await http.GetAsync("x", ("private", "query-value"));

        Assert.Equal(ErrorType.Unavailable, result.Error.Type);
        Assert.NotEmpty(http.Log.Entries);
        Assert.All([result.Error.Message, .. http.Log.Entries], text =>
        {
            Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
            Assert.DoesNotContain("query-value", text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Pinning_MatchingCertificateAccepted()
    {
        (X509Certificate2 certificate, string fingerprint) = PluginServer.CreateCertificate();
        using (certificate)
        {
            await using PluginServer server = await PluginServer.StartAsync(certificate);
            using var http = new HttpFixture(server.Url) { Fingerprint = fingerprint };

            Assert.Equal("https", server.Url.Scheme);
            Assert.Equal(200, (await http.GetAsync("x")).Value.Status);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OtherOrUnknownCertificate_UnavailableAndNothingSent(bool pinned)
    {
        (X509Certificate2 certificate, _) = PluginServer.CreateCertificate();
        using (certificate)
        {
            await using PluginServer server = await PluginServer.StartAsync(certificate);
            using var http = new HttpFixture(server.Url) { Auth = Header(), Fingerprint = pinned ? new string('A', 64) : null };

            Result<PluginHttpResponse> result = await http.GetAsync("x");

            Assert.Equal(ErrorType.Unavailable, result.Error.Type);
            Assert.Contains("certificate", result.Error.Message, StringComparison.Ordinal);
            Assert.Empty(server.Requests);
        }
    }
}
