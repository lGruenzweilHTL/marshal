using System.Net;
using System.Text.Json;
using Marshal.Core.Models;

namespace Marshal.Api.Models;

/// <summary>
/// Listing requests only: Ollama's <c>/api/tags</c>, an OpenAI-compatible server's <c>/models</c> and Anthropic's
/// <c>/v1/models/{id}</c>. They are metadata reads that cost nothing, even at a cloud provider. Error bodies are never
/// read into a result, so text of an external server cannot reach a warning.
/// </summary>
internal sealed class HttpModelCatalogProbe(IHttpClientFactory clients) : IModelCatalogProbe
{
    /// <summary>The name of the HTTP client the probe uses.</summary>
    internal const string ClientName = "model-catalog";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(5);
    private static readonly Uri _defaultOllama = new("http://localhost:11434");
    private static readonly Uri _defaultAnthropic = new("https://api.anthropic.com");

    public async Task<ModelAvailability> ProbeAsync(ModelEndpoint target, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            using HttpClient client = clients.CreateClient(ClientName);
            return target.Provider switch
            {
                ModelProviders.Ollama => await ProbeOllamaAsync(client, target, timeout.Token),
                ModelProviders.OpenAiCompatible => await ProbeOpenAiAsync(client, target, timeout.Token),
                ModelProviders.Anthropic => await ProbeAnthropicAsync(client, target, timeout.Token),
                _ => ModelAvailability.Available,
            };
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return ModelAvailability.Unreachable;
        }
    }

    private static async Task<ModelAvailability> ProbeOllamaAsync(HttpClient client, ModelEndpoint target, CancellationToken ct)
    {
        using HttpResponseMessage response = await client.GetAsync(Combine(target.Endpoint ?? _defaultOllama, "api/tags"), ct);
        if (!response.IsSuccessStatusCode)
            return ModelAvailability.Unreachable;

        using JsonDocument body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!body.RootElement.TryGetProperty("models", out JsonElement models) || models.ValueKind != JsonValueKind.Array)
            return ModelAvailability.Unreachable;

        // "qwen3" means "qwen3:latest" to Ollama.
        string wanted = target.Model.Contains(':', StringComparison.Ordinal) ? target.Model : target.Model + ":latest";
        bool found = models.EnumerateArray().Any(model =>
            (model.TryGetProperty("name", out JsonElement name) && name.GetString() == wanted)
            || (model.TryGetProperty("model", out JsonElement id) && id.GetString() == wanted));
        return found ? ModelAvailability.Available : ModelAvailability.Missing;
    }

    private static async Task<ModelAvailability> ProbeOpenAiAsync(HttpClient client, ModelEndpoint target, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Combine(target.Endpoint ?? new Uri("http://localhost/v1"), "models"));
        if (!string.IsNullOrEmpty(target.ApiKey))
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", target.ApiKey);

        using HttpResponseMessage response = await client.SendAsync(request, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return ModelAvailability.Unauthorized;
        // Not every OpenAI-compatible server lists its models; an absent listing says nothing about the model.
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
            return ModelAvailability.Available;
        if (!response.IsSuccessStatusCode)
            return ModelAvailability.Unreachable;

        using JsonDocument body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!body.RootElement.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Array)
            return ModelAvailability.Available;

        return data.EnumerateArray().Any(model => model.TryGetProperty("id", out JsonElement id) && id.GetString() == target.Model)
            ? ModelAvailability.Available
            : ModelAvailability.Missing;
    }

    private static async Task<ModelAvailability> ProbeAnthropicAsync(HttpClient client, ModelEndpoint target, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Combine(target.Endpoint ?? _defaultAnthropic, "v1/models/" + Uri.EscapeDataString(target.Model)));
        request.Headers.Add("x-api-key", target.ApiKey ?? "");
        request.Headers.Add("anthropic-version", "2023-06-01");

        using HttpResponseMessage response = await client.SendAsync(request, ct);
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ModelAvailability.Unauthorized,
            HttpStatusCode.NotFound => ModelAvailability.Missing,
            // A rate limit means the key and the provider work.
            HttpStatusCode.TooManyRequests => ModelAvailability.Available,
            _ when response.IsSuccessStatusCode => ModelAvailability.Available,
            _ => ModelAvailability.Unreachable,
        };
    }

    private static Uri Combine(Uri baseAddress, string path)
    {
        string text = baseAddress.AbsoluteUri;
        return new Uri(text.EndsWith('/') ? text + path : text + "/" + path);
    }
}
