using Microsoft.Extensions.AI;

namespace Marshal.Api.Models;

/// <summary>
/// Applies a model's <c>maxOutputTokens</c> and, for Ollama, its <c>contextLength</c> to every call. A limit the call
/// sets itself wins, so a short helper call stays short.
/// </summary>
internal sealed class ModelCallLimits(IChatClient inner, int? maxOutputTokens, int? contextLength = null) : DelegatingChatClient(inner)
{
    /// <summary>The key of Ollama's context size in <see cref="ChatOptions.AdditionalProperties"/>.</summary>
    internal const string NumCtx = "num_ctx";

    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetResponseAsync(messages, With(options), cancellationToken);

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetStreamingResponseAsync(messages, With(options), cancellationToken);

    private ChatOptions With(ChatOptions? options)
    {
        ChatOptions copy = options?.Clone() ?? new ChatOptions();
        copy.MaxOutputTokens ??= maxOutputTokens;
        if (contextLength is { } length)
        {
            copy.AdditionalProperties ??= [];
            copy.AdditionalProperties.TryAdd(NumCtx, length);
        }

        return copy;
    }
}
