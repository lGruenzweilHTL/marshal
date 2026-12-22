using Marshal.Abstractions;

namespace Marshal.Api.Cli.Checks;

/// <summary>One thing <c>marshal check</c> proves works: a model answers, Home Assistant accepts the token, a printer replies.</summary>
internal interface IInstanceCheck
{
    /// <summary>Short name printed in front of the result, for example <c>model:fast</c>.</summary>
    string Id { get; }

    Task<InstanceCheckResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Lists the checks of one area. Asked when the command runs, so a source reads the configuration then and returns
/// nothing for what is not configured.
/// </summary>
internal interface IInstanceCheckSource
{
    IEnumerable<IInstanceCheck> GetChecks();
}

internal enum InstanceCheckStatus
{
    Ok,
    Failed,
    Skipped,
}

/// <summary>The outcome of one check. Texts never carry a secret or text of the external server.</summary>
internal sealed record InstanceCheckResult(InstanceCheckStatus Status, string Message, string? Fix = null)
{
    public static InstanceCheckResult Ok(string message) => new(InstanceCheckStatus.Ok, message);

    public static InstanceCheckResult Skipped(string message) => new(InstanceCheckStatus.Skipped, message);

    public static InstanceCheckResult Failed(string message, string fix) => new(InstanceCheckStatus.Failed, message, fix);

    /// <summary>Failure of an integration call, described by the error's type and code only.</summary>
    public static InstanceCheckResult FromError(Error error, string service) => error.Type switch
    {
        ErrorType.Forbidden => Failed($"{service} refused the credentials ({error.Code}).", "Check the API key, token or password secret and that its value is still valid."),
        ErrorType.NotFound => Failed($"{service} answered, but not at the configured address ({error.Code}).", "Check the URL in marshal.yaml, including the path."),
        ErrorType.Unavailable => Failed($"{service} could not be reached ({error.Code}).", "Check the URL in marshal.yaml and that the service is running and reachable from the Marshal container."),
        _ => Failed($"{service} did not answer as expected ({error.Code}).", "Check the URL and the credentials in marshal.yaml; the log of the service tells more."),
    };
}

/// <summary>A check that runs one read-only call of an integration client.</summary>
internal sealed class ServiceCheck(string id, string service, Func<CancellationToken, Task<Result>> call) : IInstanceCheck
{
    public string Id => id;

    public async Task<InstanceCheckResult> RunAsync(CancellationToken cancellationToken)
    {
        Result result = await call(cancellationToken);
        return result.IsSuccess ? InstanceCheckResult.Ok($"{service} answered.") : InstanceCheckResult.FromError(result.Error, service);
    }
}

/// <summary>Required secrets that no secret store holds: one failed check each, naming the option path only.</summary>
internal sealed class MissingSecretsSource(IReadOnlyList<string> paths) : IInstanceCheckSource
{
    public IEnumerable<IInstanceCheck> GetChecks() => paths.Select(path => (IInstanceCheck)new FixedCheck($"secret:{path}", InstanceCheckResult.Failed("The secret named there is not set.", "Create the file in the secrets folder (or set the environment variable) with the secret's name.")));

    private sealed class FixedCheck(string id, InstanceCheckResult result) : IInstanceCheck
    {
        public string Id => id;

        public Task<InstanceCheckResult> RunAsync(CancellationToken cancellationToken) => Task.FromResult(result);
    }
}
