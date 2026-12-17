using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Secrets;

namespace Marshal.Plugins.Settings;

/// <summary>
/// Secret names in <c>/config/plugins.yaml</c>, so the secrets view lists them with their resolution state.
/// </summary>
public sealed class PluginSecretReferences(YamlPluginSettings settings) : ISecretReferenceSource
{
    /// <inheritdoc />
    public Task<IReadOnlyList<SecretReference>> ListAsync(OwnerId owner, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<SecretReference>>(
        [
            .. from id in settings.PluginIds
               let values = settings.Find(id)
               where values is not null
               from connection in values.Connections.OrderBy(pair => pair.Key, StringComparer.Ordinal)
               where SecretName.IsValid(connection.Value.AuthSecret)
               select new SecretReference(SecretName.Create(connection.Value.AuthSecret).Value, $"{values.File}: {values.KeyPrefix}.connections.{connection.Key}.authSecret", OwnerScoped: false),
        ]);
}
