using System.ClientModel;
using System.ClientModel.Primitives;
using Anthropic;
using Marshal.Core.Models;
using Microsoft.Extensions.AI;
using OllamaSharp;
using OpenAI;

namespace Marshal.Api.Models;

/// <summary>
/// Creates provider clients. The only place that knows the provider SDKs.
/// </summary>
internal sealed class ProviderChatClientFactory : IChatClientFactory
{
    /// <summary>What Anthropic models may write when <c>maxOutputTokens</c> is not set; the API requires a limit.</summary>
    internal const int AnthropicDefaultMaxOutputTokens = 16000;

    private static readonly Uri _defaultOllama = new("http://localhost:11434");

    private readonly HttpMessageHandler? _handler;

    public ProviderChatClientFactory()
    {
    }

    /// <summary>Sends every provider request through <paramref name="handler"/> (tests capture the requests).</summary>
    internal ProviderChatClientFactory(HttpMessageHandler handler) => _handler = handler;

    public IChatClient Create(string key, ModelOptions options) => ModelTelemetry.Instrument(CreateProvider(key, options));

    private ModelCallLimits CreateProvider(string key, ModelOptions options) => options.Provider switch
    {
        ModelProviders.Ollama => new ModelCallLimits(
            new OllamaApiClient(_handler is null ? new HttpClient { BaseAddress = options.Endpoint ?? _defaultOllama } : new HttpClient(_handler) { BaseAddress = options.Endpoint ?? _defaultOllama }, options.Model),
            options.MaxOutputTokens,
            options.ContextLength),
        ModelProviders.OpenAiCompatible => new ModelCallLimits(
            new OpenAIClient(
                    new ApiKeyCredential(options.ApiKey ?? "none"),
                    new OpenAIClientOptions { Endpoint = options.Endpoint, Transport = _handler is null ? null : new HttpClientPipelineTransport(new HttpClient(_handler)) })
                .GetChatClient(options.Model)
                .AsIChatClient(),
            options.MaxOutputTokens),
        ModelProviders.Anthropic => new ModelCallLimits(CreateAnthropic(options), options.MaxOutputTokens ?? AnthropicDefaultMaxOutputTokens),
        _ => throw new InvalidOperationException($"models.{key}.provider '{options.Provider}' is not supported."),
    };

    private AnthropicPromptCaching CreateAnthropic(ModelOptions options)
    {
        string key = options.ApiKey ?? throw new InvalidOperationException("Anthropic API key was not resolved.");
        string baseUrl = options.Endpoint?.ToString() ?? "https://api.anthropic.com";
        AnthropicClient client = _handler is null
            ? new AnthropicClient { ApiKey = key, BaseUrl = baseUrl }
            : new AnthropicClient { ApiKey = key, BaseUrl = baseUrl, HttpClient = new HttpClient(_handler), MaxRetries = 0 };
        return new AnthropicPromptCaching(client.AsIChatClient(options.Model));
    }
}
