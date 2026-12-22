using System.Net;
using System.Text;
using System.Text.Json;
using Marshal.Api.Models;
using Marshal.Core.Models;
using Microsoft.Extensions.AI;

namespace Marshal.Api.Tests.Models;

/// <summary>
/// The output limit and the context length reach the provider: each test captures the real outgoing request of the
/// provider SDK that <see cref="ProviderChatClientFactory"/> builds.
/// </summary>
public sealed class ModelRequestLimitsTests
{
    private const string AnthropicReply = """
        event: message_start
        data: {"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"claude-sonnet-4-5","content":[],"stop_reason":null,"stop_sequence":null,"usage":{"input_tokens":10,"output_tokens":1}}}

        event: content_block_start
        data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Hi."}}

        event: content_block_stop
        data: {"type":"content_block_stop","index":0}

        event: message_delta
        data: {"type":"message_delta","delta":{"stop_reason":"max_tokens","stop_sequence":null},"usage":{"output_tokens":2}}

        event: message_stop
        data: {"type":"message_stop"}


        """;

    private const string OllamaReply = """
        {"model":"qwen3","created_at":"2026-10-12T10:00:00Z","message":{"role":"assistant","content":"Hi."},"done":true,"done_reason":"length","prompt_eval_count":10,"eval_count":5}

        """;

    private const string OpenAiReply = """
        data: {"id":"c1","object":"chat.completion.chunk","created":1,"model":"qwen3","choices":[{"index":0,"delta":{"role":"assistant","content":"Hi."},"finish_reason":"length"}]}

        data: [DONE]


        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anthropic_WithoutSetting_RequestsTheLargeDefault()
    {
        var server = new FakeHttp("text/event-stream", AnthropicReply);

        await StreamAsync(Create(server, new ModelOptions { Provider = ModelProviders.Anthropic, Model = "claude-sonnet-4-5", ApiKey = "k" }));

        Assert.Equal(16000, server.Body.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task Anthropic_WithSetting_RequestsIt()
    {
        var server = new FakeHttp("text/event-stream", AnthropicReply);

        await StreamAsync(Create(server, new ModelOptions { Provider = ModelProviders.Anthropic, Model = "claude-sonnet-4-5", ApiKey = "k", MaxOutputTokens = 4000 }));

        Assert.Equal(4000, server.Body.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task Anthropic_CallWithItsOwnSmallerLimit_KeepsIt()
    {
        var server = new FakeHttp("text/event-stream", AnthropicReply);

        await StreamAsync(Create(server, new ModelOptions { Provider = ModelProviders.Anthropic, Model = "claude-sonnet-4-5", ApiKey = "k" }), new ChatOptions { MaxOutputTokens = 300 });

        Assert.Equal(300, server.Body.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task Anthropic_ReplyEndedAtTheLimit_HasFinishReasonLength()
    {
        var server = new FakeHttp("text/event-stream", AnthropicReply);

        List<ChatResponseUpdate> updates = await StreamAsync(Create(server, new ModelOptions { Provider = ModelProviders.Anthropic, Model = "claude-sonnet-4-5", ApiKey = "k" }));

        Assert.Equal(ChatFinishReason.Length, updates.ToChatResponse().FinishReason);
    }

    [Fact]
    public async Task Ollama_SendsTheContextLengthAndNoLimitByDefault()
    {
        var server = new FakeHttp("application/x-ndjson", OllamaReply);

        await StreamAsync(Create(server, new ModelOptions { Provider = ModelProviders.Ollama, Model = "qwen3", Endpoint = new Uri("http://ollama.test"), ContextLength = 32768 }));

        JsonElement options = server.Body.GetProperty("options");
        Assert.Equal(32768, options.GetProperty("num_ctx").GetInt32());
        Assert.False(options.TryGetProperty("num_predict", out _), server.Body.ToString());
    }

    [Fact]
    public async Task Ollama_WithSetting_SendsTheOutputLimit()
    {
        var server = new FakeHttp("application/x-ndjson", OllamaReply);

        await StreamAsync(Create(server, new ModelOptions { Provider = ModelProviders.Ollama, Model = "qwen3", Endpoint = new Uri("http://ollama.test"), MaxOutputTokens = 2000 }));

        Assert.Equal(2000, server.Body.GetProperty("options").GetProperty("num_predict").GetInt32());
    }

    [Fact]
    public async Task OpenAiCompatible_WithoutSetting_SendsNoLimit()
    {
        var server = new FakeHttp("text/event-stream", OpenAiReply);

        await StreamAsync(Create(server, new ModelOptions { Provider = ModelProviders.OpenAiCompatible, Model = "qwen3", Endpoint = new Uri("http://llama.test/v1") }));

        Assert.False(server.Body.TryGetProperty("max_completion_tokens", out _), server.Body.ToString());
        Assert.False(server.Body.TryGetProperty("max_tokens", out _), server.Body.ToString());
    }

    [Fact]
    public async Task OpenAiCompatible_WithSetting_SendsTheLimit()
    {
        var server = new FakeHttp("text/event-stream", OpenAiReply);

        await StreamAsync(Create(server, new ModelOptions { Provider = ModelProviders.OpenAiCompatible, Model = "qwen3", Endpoint = new Uri("http://llama.test/v1"), MaxOutputTokens = 1500 }));

        Assert.Equal(1500, server.Body.GetProperty("max_completion_tokens").GetInt32());
    }

    private static IChatClient Create(FakeHttp server, ModelOptions options) => new ProviderChatClientFactory(server).Create("test", options);

    private static async Task<List<ChatResponseUpdate>> StreamAsync(IChatClient client, ChatOptions? options = null)
    {
        List<ChatResponseUpdate> updates = [];
        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")], options, Ct))
            updates.Add(update);
        return updates;
    }

    private sealed class FakeHttp(string contentType, string body) : HttpMessageHandler
    {
        public JsonElement Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.Replace("\r\n", "\n", StringComparison.Ordinal), Encoding.UTF8, contentType) };
        }
    }
}
