using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Printers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Marshal.Integrations.Moonraker;

/// <summary>
/// Webcams from Moonraker's <c>/server/webcams/list</c>; relative URLs (the usual <c>/webcam/?action=…</c>) are
/// resolved against the printer URL.
/// </summary>
public sealed partial class MoonrakerWebcams(IOptions<PrinterOptions> options, IHttpClientFactory httpClients, ILogger<MoonrakerWebcams>? logger = null) : IPrinterWebcams
{
    private readonly MoonrakerRest _rest = new(options, httpClients, logger);

    public async Task<Result<PrinterWebcam>> FindAsync(string printer, CancellationToken cancellationToken)
    {
        Result<JsonElement> result = await _rest.RequestAsync(printer, HttpMethod.Get, "server/webcams/list", null, cancellationToken);
        if (result.IsFailure)
            return result.Error;

        PrinterConfig config = _rest.Find(printer)!;
        if (result.Value.TryGetProperty("webcams", out JsonElement webcams) && webcams.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement webcam in webcams.EnumerateArray())
            {
                bool enabled = !webcam.TryGetProperty("enabled", out JsonElement flag) || flag.ValueKind != JsonValueKind.False;
                if (enabled && Resolve(config, MoonrakerRest.Text(webcam, "snapshot_url")) is { } snapshot)
                    return new PrinterWebcam(MoonrakerRest.Text(webcam, "name") ?? "webcam", snapshot, Resolve(config, MoonrakerRest.Text(webcam, "stream_url")));
            }
        }

        return PrinterErrors.NoWebcam(config.Name);
    }

    public async Task<Result<WebcamFeed>> OpenStreamAsync(string printer, CancellationToken cancellationToken)
    {
        Result<PrinterWebcam> webcam = await FindAsync(printer, cancellationToken);
        if (webcam.IsFailure)
            return webcam.Error;
        if (webcam.Value.StreamUrl is not { } url)
            return PrinterErrors.NoWebcam(webcam.Value.Name);

        HttpResponseMessage? response = null;
        try
        {
            response = await httpClients.CreateClient(MoonrakerRest.WebcamClientName).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                int status = (int)response.StatusCode;
                response.Dispose();
                return PrinterErrors.SnapshotFailed(printer, WebcamStatus.Describe(status, "stream"));
            }

            string contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            return new WebcamFeed(contentType, await response.Content.ReadAsStreamAsync(cancellationToken), response);
        }
        catch (HttpRequestException exception)
        {
            response?.Dispose();
            LogStreamFailed(exception, printer);
            return PrinterErrors.SnapshotFailed(printer, exception.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            response?.Dispose();
            LogStreamTimeout(printer);
            return PrinterErrors.SnapshotFailed(printer, "the webcam did not answer in time.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webcam stream of printer {Printer} failed")]
    private partial void LogStreamFailed(Exception exception, string printer);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webcam stream of printer {Printer} did not answer in time")]
    private partial void LogStreamTimeout(string printer);

    private static Uri? Resolve(PrinterConfig config, string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(config.BaseUri(), url, out Uri? resolved))
            return null;

        return resolved.Scheme == Uri.UriSchemeHttp || resolved.Scheme == Uri.UriSchemeHttps ? resolved : null;
    }
}

/// <summary>Wording for a webcam answering a non-success status.</summary>
internal static class WebcamStatus
{
    public static string Describe(int status, string what) => status switch
    {
        401 or 403 => $"the webcam {what} answered HTTP {status}; it needs authentication Marshal does not send.",
        _ => $"the webcam {what} answered HTTP {status}.",
    };
}
