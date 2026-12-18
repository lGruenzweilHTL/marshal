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
}
