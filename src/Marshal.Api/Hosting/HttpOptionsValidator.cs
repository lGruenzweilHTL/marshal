using Microsoft.Extensions.Options;

namespace Marshal.Api.Hosting;

/// <summary>
/// Validates <c>http</c>; messages name the offending key.
/// </summary>
internal sealed class HttpOptionsValidator : IValidateOptions<HttpOptions>
{
    public ValidateOptionsResult Validate(string? name, HttpOptions options)
    {
        var errors = new List<string>();
        // UsePathBase throws on a value without the leading slash, and a trailing slash never matches a request path.
        if (!string.IsNullOrWhiteSpace(options.PathBase) && (!options.PathBase.StartsWith('/') || options.PathBase.EndsWith('/')))
            errors.Add("http.pathBase must start with '/' and not end with '/'.");
        if (string.IsNullOrWhiteSpace(options.Urls))
            errors.Add("http.urls is required.");

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
