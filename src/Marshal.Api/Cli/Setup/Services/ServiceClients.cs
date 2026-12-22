using Marshal.Abstractions;
using Marshal.Abstractions.Secrets;
using Marshal.Api.Cli.Checks;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// What the integrations' own clients need to run in the setup container: an HTTP client factory over the setup's handler (one
/// attempt, a short timeout, no retry) and the secrets of the draft as a secret store. The tests of services reuse the clients
/// of Marshal itself with it, so a service is tested the way the running instance will call it.
/// </summary>
internal static class ServiceClients
{
    public static IHttpClientFactory Factory(SetupHttp http) => new SetupClientFactory(http);

    public static Abstractions.Secrets.ISecretStore Secrets(SetupDraft draft) => new DraftSecrets(draft);

    /// <summary>The outcome of a read-only call of a client as a test result: the same words as <c>marshal check</c>.</summary>
    public static ProbeResult From(Result result, string service)
    {
        if (result.IsSuccess)
            return new ProbeResult(ProbeStatus.Ok);

        var failed = InstanceCheckResult.FromError(result.Error, service);
        return new ProbeResult(ProbeStatus.Warning, $"{failed.Message} {failed.Fix}");
    }

    private sealed class SetupClientFactory(SetupHttp http) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(http.Handler, disposeHandler: false) { Timeout = http.Timeout };
    }

    private sealed class DraftSecrets(SetupDraft draft) : Abstractions.Secrets.ISecretStore
    {
        public Task<Result<string>> GetAsync(SecretName name, CancellationToken cancellationToken) => Task.FromResult(Find(name));

        public Task<Result<string>> GetForOwnerAsync(SecretName name, Abstractions.Identity.OwnerId owner, CancellationToken cancellationToken) => Task.FromResult(Find(name));

        private Result<string> Find(SecretName name) =>
            draft.Secrets.TryGetValue(name.Value, out string? value)
                ? value
                : new Error("secret.not_found", "The secret is not set.", ErrorType.NotFound);
    }
}
