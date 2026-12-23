namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// What the operator answered for one service (or one item of it: a printer, a CalDAV account, a repository), by question id.
/// The names of the secrets it asked for are remembered so that clearing the service removes them from the draft too.
/// </summary>
internal sealed class ServiceAnswers
{
    public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>The items of a service that can be added several times (empty for the others).</summary>
    public List<ServiceAnswers> Items { get; } = [];

    /// <summary>The names of the secrets asked for, in <see cref="SetupDraft.Secrets"/>.</summary>
    public HashSet<string> SecretNames { get; } = new(StringComparer.Ordinal);

    public string Get(string key) => Values.GetValueOrDefault(key, "");

    public void Set(string key, string value) => Values[key] = value;
}

/// <summary>A file a service adds to <c>config/</c>.</summary>
/// <param name="Path">Relative to <c>config/</c>, with <c>/</c> separators.</param>
/// <param name="Content">The text.</param>
internal sealed record ServiceFile(string Path, string Content);
