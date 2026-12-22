using System.Security.Authentication;
using System.Text.Json;

namespace Marshal.Api.Cli.Setup;

/// <summary>Which server of the draft a model probe asks.</summary>
internal enum ModelRole
{
    /// <summary>The server of the fast and standard model.</summary>
    Chat,

    /// <summary>The server of the embedding model.</summary>
    Embedding,
}

/// <summary>
/// Lists the models of a model server with the address and key of the draft: Ollama (<c>/api/tags</c>), an OpenAI-compatible
/// server (<c>/models</c>) or Anthropic (<c>/v1/models</c>). Listing costs nothing, even at a cloud provider. A key the server
/// refuses and a server that does not answer are warnings with fixed texts. The Ollama container of this install
/// (<c>http://ollama:11434</c>) does not exist yet: not testable.
/// </summary>
internal sealed class ModelServerProbe(SetupHttp http, ModelRole role, Uri anthropicApi) : ISetupProbe
{
    /// <summary>Anthropic's API.</summary>
    public static readonly Uri AnthropicApi = new("https://api.anthropic.com/");

    public async Task<ProbeResult> ProbeAsync(SetupDraft draft, CancellationToken cancellationToken)
    {
        (string provider, string endpoint, string? key) = role == ModelRole.Chat
            ? (draft.Provider, draft.ModelEndpoint, draft.Secrets.GetValueOrDefault(draft.Provider == "anthropic" ? SetupWizard.AnthropicKey : SetupWizard.OpenAiKey))
            : (draft.EmbeddingProvider, draft.EmbeddingEndpoint, EmbeddingKey(draft));

        Uri baseUri = provider == "anthropic" ? anthropicApi : new Uri(endpoint.TrimEnd('/') + "/");
        if (provider != "anthropic" && baseUri.Host == "ollama")
            return new ProbeResult(ProbeStatus.NotTestable);

        string name = provider == "anthropic" ? "Anthropic" : baseUri.Host;
        try
        {
            HttpReply reply = provider switch
            {
                "anthropic" => await http.GetAsync(new Uri(baseUri, "v1/models?limit=1000"), request =>
                {
                    request.Headers.Add("x-api-key", key ?? "");
                    request.Headers.Add("anthropic-version", "2023-06-01");
                }, cancellationToken),
                "openai-compatible" => await http.GetAsync(new Uri(baseUri, "models"), request =>
                {
                    if (!string.IsNullOrEmpty(key))
                        request.Headers.Authorization = new("Bearer", key);
                }, cancellationToken),
                _ => await http.GetAsync(new Uri(baseUri, "api/tags"), null, cancellationToken),
            };
            return Evaluate(provider, name, reply);
        }
        catch (HttpRequestException failure) when (failure.InnerException is AuthenticationException)
        {
            return Warn($"The certificate of {name} is not trusted. Use its http:// address or a server with a trusted certificate.");
        }
        catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            string hint = name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ? " Containers cannot resolve .local names: enter the IP address." : "";
            return Warn($"The model server {name} did not answer. Check the address and that it is running.{hint}");
        }
    }

    private static string? EmbeddingKey(SetupDraft draft) =>
        draft.EmbeddingUsesChatKey
            ? draft.Secrets.GetValueOrDefault(SetupWizard.OpenAiKey)
            : draft.Secrets.GetValueOrDefault(SetupWizard.EmbeddingKey);

    private static ProbeResult Evaluate(string provider, string name, HttpReply reply)
    {
        if (reply.Status is 401 or 403)
            return Warn($"{name} refused the API key. Check the key and enter it again.");
        // Not every OpenAI-compatible server lists its models: no listing says nothing.
        if (provider == "openai-compatible" && reply.Status is 404 or 405)
            return new ProbeResult(ProbeStatus.Ok);
        if (reply.Status is < 200 or >= 300)
            return Warn($"{name} answered with status {reply.Status}. Check the address.");

        return new ProbeResult(ProbeStatus.Ok) { Models = ReadModels(provider, reply.Body) };
    }

    private static List<string> ReadModels(string provider, JsonElement? body)
    {
        if (body is not { ValueKind: JsonValueKind.Object } root)
            return [];

        (string list, string property) = provider == "ollama" ? ("models", "name") : ("data", "id");
        if (!root.TryGetProperty(list, out JsonElement items) || items.ValueKind != JsonValueKind.Array)
            return [];

        return [.. items.EnumerateArray().Select(item => item.TryGetProperty(property, out JsonElement value) ? value.GetString() : null).OfType<string>().Where(model => model.Length > 0)];
    }

    private static ProbeResult Warn(string message) => new(ProbeStatus.Warning, message);
}
