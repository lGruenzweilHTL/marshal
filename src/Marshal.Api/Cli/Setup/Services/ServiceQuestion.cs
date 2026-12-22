using System.Text;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>How a question of a service is asked.</summary>
internal enum ServiceQuestionKind
{
    /// <summary>Free text.</summary>
    Text,

    /// <summary>An address of a server Marshal reaches from its container (an address of this machine is rewritten).</summary>
    Url,

    /// <summary>A secret value, typed hidden and written to <c>secrets/</c>.</summary>
    Secret,
}

/// <summary>
/// One question of a service, declared as data: the runner asks it, stores the answer under <see cref="Id"/> and builds the
/// answer ids of non-interactive mode and the list of secrets from the same declaration.
/// </summary>
/// <param name="Id">The answer's id (an option of <c>--non-interactive</c>); for a secret only a label.</param>
/// <param name="Text">The question.</param>
internal sealed record ServiceQuestion(string Id, string Text)
{
    public ServiceQuestionKind Kind { get; init; }

    public string Default { get; init; } = "";

    public string? Hint { get; init; }

    public bool Required { get; init; }

    public Func<string, string?>? Validate { get; init; }

    /// <summary>Checks the value against the other items of a repeating service (the id of an account must be unique).</summary>
    public Func<string, IReadOnlyList<ServiceAnswers>, string?>? ValidateAmong { get; init; }

    /// <summary>Asked for the first item of a repeating service only (one GitHub token for every repository).</summary>
    public bool FirstItemOnly { get; init; }

    /// <summary>The question applies only when this is true for the answers so far.</summary>
    public Func<ServiceAnswers, bool>? When { get; init; }

    /// <summary>A secret: its name, or the start of it when <see cref="SecretSuffixKey"/> is set.</summary>
    public string SecretBase { get; init; } = "";

    /// <summary>A secret: the answer whose value ends the name (<c>moonraker_</c> + the printer's name).</summary>
    public string? SecretSuffixKey { get; init; }

    public string SecretName(ServiceAnswers answers) =>
        SecretSuffixKey is null ? SecretBase : SecretBase + Sanitize(answers.Get(SecretSuffixKey));

    // A secret name is lowercase letters, digits and underscores.
    private static string Sanitize(string value)
    {
        var name = new StringBuilder();
        foreach (char c in value.ToLowerInvariant())
            name.Append(char.IsAsciiLetterOrDigit(c) ? c : '_');
        return name.ToString();
    }
}
