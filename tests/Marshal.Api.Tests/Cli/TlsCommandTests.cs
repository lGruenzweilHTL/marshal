using Marshal.Api.Cli;
using Marshal.Api.Hosting;
using Marshal.Api.Tls;
using Marshal.Core.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Tests.Cli;

public sealed class TlsCommandTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("marshal-tls-cli-").FullName;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public void Dispose() => Directory.Delete(_data, recursive: true);

    [Fact]
    public void Export_PrintsTheRootCertificateAndNeverItsKey()
    {
        var store = new LocalCertificateStore(
            Options.Create(new PathsOptions { Data = _data }),
            Options.Create(new HttpOptions { LocalCertificate = { Enabled = true, Names = ["10.0.0.35"] } }),
            TimeProvider.System, NullLogger<LocalCertificateStore>.Instance);
        store.Ensure();

        int exit = Command().Run(["export"]);

        Assert.Equal(0, exit);
        Assert.Equal(store.RootPem.ReplaceLineEndings("\n").TrimEnd(), _output.ToString().ReplaceLineEndings("\n").TrimEnd());
        Assert.DoesNotContain("PRIVATE KEY", _output.ToString(), StringComparison.Ordinal);
        Assert.Equal("", _error.ToString());
    }

    [Fact]
    public void Export_WithoutACertificate_SaysHowToCreateOne()
    {
        int exit = Command().Run(["export"]);

        Assert.Equal(1, exit);
        Assert.Equal("", _output.ToString());
        Assert.Contains("http.localCertificate", _error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Export_UnreadableFile_FailsWithoutPrintingIt()
    {
        Directory.CreateDirectory(Path.Combine(_data, "tls"));
        File.WriteAllText(Path.Combine(_data, "tls", "root.pem"), "-----BEGIN PRIVATE KEY-----\nnot a key\n");

        int exit = Command().Run(["export"]);

        Assert.Equal(1, exit);
        Assert.Equal("", _output.ToString());
        Assert.DoesNotContain("not a key", _error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData]
    [InlineData("import")]
    [InlineData("export", "extra")]
    public void Arguments_PrintUsage(params string[] args)
    {
        int exit = Command().Run(args);

        Assert.Equal(2, exit);
        Assert.Contains("marshal tls export", _error.ToString(), StringComparison.Ordinal);
    }

    private TlsCommand Command() => new(_data, _output, _error);
}
