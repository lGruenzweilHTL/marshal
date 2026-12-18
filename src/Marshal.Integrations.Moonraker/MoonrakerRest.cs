using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Abstractions.Printers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Marshal.Integrations.Moonraker;

/// <summary>
/// Moonraker REST calls with the printer's <c>X-Api-Key</c>, unwrapping <c>{"result": ...}</c> and mapping failures
/// to printer errors.
/// </summary>
internal sealed partial class MoonrakerRest(IOptions<PrinterOptions> options, IHttpClientFactory httpClients, ILogger? logger = null)
{
    private readonly ILogger _logger = logger ?? NullLogger.Instance;

    /// <summary>Name of the <see cref="HttpClient"/> (resilience pipeline configured by the host).</summary>
    public const string HttpClientName = "moonraker";

    /// <summary>Name of the <see cref="HttpClient"/> for webcam images and streams (no timeout, no retries).</summary>
    public const string WebcamClientName = "moonraker-webcam";

    public PrinterConfig? Find(string printer) =>
        options.Value.Printers.FirstOrDefault(config => config.Url is not null && string.Equals(config.Name, printer, StringComparison.OrdinalIgnoreCase));

    public HttpClient Client() => httpClients.CreateClient(HttpClientName);

    public async Task<Result<JsonElement>> RequestAsync(string printer, HttpMethod method, string path, JsonObject? body, CancellationToken cancellationToken)
    {
        if (Find(printer) is not { } config)
            return PrinterErrors.NotFound(printer);

        using var request = new HttpRequestMessage(method, new Uri(config.BaseUri(), path));
        if (config.ApiKey is not null)
            request.Headers.Add("X-Api-Key", config.ApiKey);
        if (body is not null)
            request.Content = JsonContent.Create(body);

        try
        {
            using HttpResponseMessage response = await Client().SendAsync(request, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return PrinterErrors.Unauthorized(config.Name);

            string payload = await response.Content.ReadAsStringAsync(cancellationToken);
            // A proxy's HTML error page, an empty body or a non-object answer: the status says more than the parse error.
            using JsonDocument? document = Parse(payload);
            if (document is null || document.RootElement.ValueKind != JsonValueKind.Object)
            {
                LogUnreadable(config.Name, (int)response.StatusCode);
                return PrinterErrors.CommandFailed(config.Name, response.IsSuccessStatusCode ? "Moonraker sent an unreadable answer." : $"HTTP {(int)response.StatusCode}");
            }

            JsonElement root = document.RootElement;
            if (!response.IsSuccessStatusCode || !root.TryGetProperty("result", out JsonElement result))
            {
                string message = root.TryGetProperty("error", out JsonElement error) && Text(error, "message") is { } text ? text : $"HTTP {(int)response.StatusCode}";
                return PrinterErrors.CommandFailed(config.Name, message);
            }

            return result.Clone();
        }
        catch (HttpRequestException exception) when (exception.HttpRequestError is HttpRequestError.InvalidResponse or HttpRequestError.ResponseEnded or HttpRequestError.HttpProtocolError)
        {
            LogRequestFailed(exception, config.Name, exception.HttpRequestError);
            return PrinterErrors.CommandFailed(config.Name, $"Moonraker sent an invalid response ({exception.HttpRequestError}).");
        }
        catch (HttpRequestException exception)
        {
            LogRequestFailed(exception, config.Name, exception.HttpRequestError);
            return PrinterErrors.Offline(config.Name);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            LogTimeout(config.Name);
            return PrinterErrors.CommandFailed(config.Name, "Moonraker did not answer in time.");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Moonraker request to printer {Printer} failed: {Error}")]
    private partial void LogRequestFailed(Exception exception, string printer, HttpRequestError error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Moonraker request to printer {Printer} timed out")]
    private partial void LogTimeout(string printer);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Moonraker of printer {Printer} answered HTTP {Status} without a JSON object")]
    private partial void LogUnreadable(string printer, int status);

    private static JsonDocument? Parse(string payload)
    {
        try
        {
            return JsonDocument.Parse(payload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? Text(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
