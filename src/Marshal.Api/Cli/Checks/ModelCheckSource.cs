using Marshal.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Cli.Checks;

/// <summary>
/// One check per configured model and one for the embedding model: the provider's listing first (reachable, key accepted,
/// model present), then one short real reply or one embedding, which is the only way to know the model loads and answers.
/// </summary>
internal sealed class ModelCheckSource(IOptions<ModelRoutingOptions> options, IChatClientFactory chat, IEmbeddingGeneratorFactory embeddings, IModelCatalogProbe probe) : IInstanceCheckSource
{
    public IEnumerable<IInstanceCheck> GetChecks()
    {
        ModelRoutingOptions routing = options.Value;
        foreach ((string key, ModelOptions model) in routing.Models.Where(entry => entry.Value is not null))
        {
            yield return new ModelCheck($"model:{key}", new ModelEndpoint(model.Provider, model.Endpoint, model.ApiKey, model.Model), probe, async cancellationToken =>
            {
                using IChatClient client = chat.Create(key, model);
                ChatResponse reply = await client.GetResponseAsync("Reply with the word ok.", new ChatOptions { MaxOutputTokens = 16 }, cancellationToken);
                return reply.Messages.Count > 0;
            });
        }

        if (routing.Embedding is { } embedding)
        {
            yield return new ModelCheck("model:embedding", new ModelEndpoint(embedding.Provider, embedding.Endpoint, embedding.ApiKey, embedding.Model), probe, async cancellationToken =>
            {
                using IEmbeddingGenerator<string, Embedding<float>> generator = embeddings.Create(embedding);
                GeneratedEmbeddings<Embedding<float>> vectors = await generator.GenerateAsync(["marshal check"], null, cancellationToken);
                return vectors.Count > 0 && vectors[0].Vector.Length > 0;
            });
        }
    }
}

internal sealed class ModelCheck(string id, ModelEndpoint target, IModelCatalogProbe probe, Func<CancellationToken, Task<bool>> answer) : IInstanceCheck
{
    public string Id => id;

    public async Task<InstanceCheckResult> RunAsync(CancellationToken cancellationToken)
    {
        string name = target.Model;
        ModelAvailability availability = await probe.ProbeAsync(target, cancellationToken);
        switch (availability)
        {
            case ModelAvailability.Unreachable:
                return InstanceCheckResult.Failed($"The provider of {name} could not be reached.", "Check the endpoint of the model in marshal.yaml and that the server is running and reachable from the Marshal container.");
            case ModelAvailability.Unauthorized:
                return InstanceCheckResult.Failed($"The provider of {name} refuses the API key.", "Check the apiKeySecret of the model and that the key is still valid.");
            case ModelAvailability.Missing when target.Provider == ModelProviders.Ollama:
                return InstanceCheckResult.Failed($"The model {name} is not on the server.", $"Download it on the Ollama host with: ollama pull {name}");
            case ModelAvailability.Missing:
                return InstanceCheckResult.Failed($"The model {name} is not available at the provider.", "Check the model name in marshal.yaml against the provider's model list.");
        }

        bool answered = await answer(cancellationToken);
        return answered
            ? InstanceCheckResult.Ok($"{name} answered.")
            : InstanceCheckResult.Failed($"{name} returned an empty answer.", "Check that the model is loaded and suited for this use (chat models for models, an embedding model for embedding).");
    }
}
