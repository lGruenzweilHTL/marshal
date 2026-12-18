using Marshal.Core.Recording;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Hosting;

/// <summary>
/// Validates <c>telemetry</c>; messages name the offending key, never its value.
/// </summary>
internal sealed class TelemetryOptionsValidator : IValidateOptions<TelemetryOptions>
{
    public ValidateOptionsResult Validate(string? name, TelemetryOptions options) =>
        options.OtlpEndpoint is { IsAbsoluteUri: false }
            ? ValidateOptionsResult.Fail("telemetry.otlpEndpoint must be an absolute URL.")
            : ValidateOptionsResult.Success;
}
