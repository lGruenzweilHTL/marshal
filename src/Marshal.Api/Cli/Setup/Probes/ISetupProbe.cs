namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Tests one answer of the wizard against the real thing, with the address the running instance will use. One attempt, a short
/// timeout, never a retry by itself (Home Assistant bans an address after failed logins), and never blocking: a failure is a
/// <see cref="ProbeStatus.Warning"/> the operator can continue past.
/// </summary>
internal interface ISetupProbe
{
    Task<ProbeResult> ProbeAsync(SetupDraft draft, CancellationToken cancellationToken);
}

/// <summary>The probes of a wizard run: Home Assistant, the chat model server and the embedding server.</summary>
internal sealed record SetupProbes(ISetupProbe HomeAssistant, ISetupProbe ChatServer, ISetupProbe EmbeddingServer)
{
    /// <summary>The HTTP access of the tests of services; null tests no service.</summary>
    public SetupHttp? Http { get; init; }

    /// <summary>The probes of a real run.</summary>
    public static SetupProbes Create(SetupHttp http) => new(
        new HomeAssistantProbe(http),
        new ModelServerProbe(http, ModelRole.Chat, ModelServerProbe.AnthropicApi),
        new ModelServerProbe(http, ModelRole.Embedding, ModelServerProbe.AnthropicApi))
    {
        Http = http,
    };

    /// <summary>Tests nothing (unit tests of other things, and the default of a wizard without network).</summary>
    public static SetupProbes None { get; } = new(new NoProbe(), new NoProbe(), new NoProbe());

    private sealed class NoProbe : ISetupProbe
    {
        public Task<ProbeResult> ProbeAsync(SetupDraft draft, CancellationToken cancellationToken) =>
            Task.FromResult(new ProbeResult(ProbeStatus.NotTestable));
    }
}
