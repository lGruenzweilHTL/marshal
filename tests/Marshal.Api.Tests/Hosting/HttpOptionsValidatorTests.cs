using Marshal.Api.Hosting;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Tests.Hosting;

public sealed class HttpOptionsValidatorTests
{
    private readonly HttpOptionsValidator _validator = new();

    [Fact]
    public void Validate_Defaults_Succeeds()
    {
        Assert.True(_validator.Validate(null, new HttpOptions()).Succeeded);
    }

    [Theory]
    [InlineData("/marshal")]
    [InlineData(null)]
    [InlineData("")]
    public void Validate_PathBase_Succeeds(string? pathBase)
    {
        Assert.True(_validator.Validate(null, new HttpOptions { PathBase = pathBase }).Succeeded);
    }

    [Theory]
    [InlineData("marshal")]
    [InlineData("/marshal/")]
    public void Validate_PathBaseWithoutLeadingOrWithTrailingSlash_NamesKey(string pathBase)
    {
        ValidateOptionsResult result = _validator.Validate(null, new HttpOptions { PathBase = pathBase });

        Assert.True(result.Failed);
        Assert.Contains("http.pathBase must start with '/' and not end with '/'.", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_BlankUrls_NamesKey()
    {
        ValidateOptionsResult result = _validator.Validate(null, new HttpOptions { Urls = " " });

        Assert.Contains("http.urls is required.", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_LocalCertificateDisabledWithJunk_Succeeds()
    {
        var options = new HttpOptions { LocalCertificate = { Enabled = false, Names = ["*.bad"], Port = 0 } };

        Assert.True(_validator.Validate(null, options).Succeeded);
    }

    [Fact]
    public void Validate_LocalCertificateWithNamesAndAddresses_Succeeds()
    {
        var options = new HttpOptions { LocalCertificate = { Enabled = true, Names = ["marshal.lan", "10.0.0.35", "fd00::35", "localhost"] } };

        Assert.True(_validator.Validate(null, options).Succeeded);
    }

    [Fact]
    public void Validate_LocalCertificateWithoutNames_NamesKey()
    {
        ValidateOptionsResult result = _validator.Validate(null, new HttpOptions { LocalCertificate = { Enabled = true } });

        Assert.Contains("http.localCertificate.names", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("*.marshal.lan")]
    [InlineData("https://marshal.lan")]
    [InlineData("marshal lan")]
    [InlineData("10.0.0.0/24")]
    [InlineData("")]
    public void Validate_LocalCertificateBadName_NamesTheEntryButNotItsValue(string name)
    {
        ValidateOptionsResult result = _validator.Validate(null, new HttpOptions { LocalCertificate = { Enabled = true, Names = ["marshal.lan", name] } });

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, failure => failure.StartsWith("http.localCertificate.names[1]", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Failures!, failure => failure.Contains("names[0]", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(70000)]
    [InlineData(8080)]
    public void Validate_LocalCertificatePort_MustBeValidAndNotThePlainHttpPort(int port)
    {
        var options = new HttpOptions { Urls = "http://0.0.0.0:8080", LocalCertificate = { Enabled = true, Names = ["10.0.0.35"], Port = port } };

        ValidateOptionsResult result = _validator.Validate(null, options);

        Assert.Contains("http.localCertificate.port", result.FailureMessage, StringComparison.Ordinal);
    }
}
