namespace Marshal.Core.Models;

/// <summary>
/// Asks a model provider, with a listing request that costs nothing, whether it is reachable, accepts the key and
/// has a model. Never a completion or embedding call.
/// </summary>
public interface IModelCatalogProbe
{
    Task<ModelAvailability> ProbeAsync(ModelEndpoint target, CancellationToken cancellationToken);
}

/// <summary>What a probe found.</summary>
public enum ModelAvailability
{
    /// <summary>The provider answered and has the model (or cannot say it has not).</summary>
    Available,

    /// <summary>No answer: connection refused, timeout or a server error.</summary>
    Unreachable,

    /// <summary>The provider refused the key.</summary>
    Unauthorized,

    /// <summary>The provider answered but does not have the model.</summary>
    Missing,
}

/// <summary>The provider, address, key and name of one configured model.</summary>
/// <param name="Provider">One of <see cref="ModelProviders"/>.</param>
/// <param name="Endpoint">Server URL; null means the provider's default.</param>
/// <param name="ApiKey">The resolved API key, when the provider uses one.</param>
/// <param name="Model">The provider's model name.</param>
public sealed record ModelEndpoint(string Provider, Uri? Endpoint, string? ApiKey, string Model);
