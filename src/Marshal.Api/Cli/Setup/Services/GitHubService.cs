using System.Text.RegularExpressions;
using Marshal.Core.Configuration.Editing;
using Marshal.Integrations.GitHub;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// Read-only GitHub access for the repository tools: one fine-grained token, any number of repositories. The test lists open
/// pull requests of the repository with the client of the tools.
/// </summary>
internal sealed partial class GitHubService : ISetupService
{
    public const string TokenSecret = "github_pat";

    public string Id => "github";

    public string Name => "GitHub repositories (read only)";

    public string DocsUrl => Docs.Page("guides/integrations/github");

    public IReadOnlyList<string> ConfigKeys => ["github"];

    public bool Later => false;

    public bool Repeats => true;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("githubRepo", "Repository (owner/name)")
        {
            Required = true,
            Hint = "for example lukas/homelab",
            Validate = value => FullName().IsMatch(value) ? null : "Enter the repository as owner/name.",
            ValidateAmong = (value, others) => ServiceInput.Unique(value, others, "githubRepo", "repository"),
        },
        new("githubId", "Name the model uses for it")
        {
            Required = true,
            Hint = "lowercase letters, digits and -, for example homelab",
            Validate = value => RepoId().IsMatch(value) ? null : "A name starts with a lowercase letter and has lowercase letters, digits or -.",
            ValidateAmong = (value, others) => ServiceInput.Unique(value, others, "githubId", "repository"),
        },
        new("github_token", "Fine-grained access token (read-only Metadata, Contents, Pull requests, Issues, Actions)")
        {
            Kind = ServiceQuestionKind.Secret,
            SecretBase = TokenSecret,
            Required = true,
            FirstItemOnly = true,
        },
    ];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft) =>
    [
        new YamlSetOperation("github.tokenSecret", TokenSecret),
        new YamlSetOperation("github.repos", draft.Data(Id).Items.ToDictionary(item => item.Get("githubId"), item => (object?)item.Get("githubRepo"))),
    ];

    public async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        string[] parts = answers.Get("githubRepo").Split('/');
        var options = new GitHubOptions { TokenSecret = TokenSecret, Repos = { [answers.Get("githubId")] = answers.Get("githubRepo") } };
        var client = new GitHubRestClient(ServiceClients.Factory(http), Options.Create(options), ServiceClients.Secrets(draft), TimeProvider.System);
        return ServiceClients.From(await client.ListPullsAsync(new GitHubRepo(answers.Get("githubId"), parts[0], parts[1]), "open", 1, cancellationToken), $"The repository {answers.Get("githubRepo")}");
    }

    public IReadOnlyList<string> OwnedPaths => ["github"];

    public bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        ServiceAnswers data = draft.Data(Id);
        foreach ((string id, ConfigDocument repo) in config.Entries("github.repos"))
        {
            var item = new ServiceAnswers();
            item.Set("githubId", id);
            item.Set("githubRepo", repo.Text(""));
            if (data.Items.Count == 0)
                ServiceInput.UseSecret(draft, item, config.Text("github.tokenSecret"));
            data.Items.Add(item);
        }

        return data.Items.Count > 0;
    }

    public string Summary(SetupDraft draft) => string.Join(", ", draft.Data(Id).Items.Select(item => item.Get("githubRepo")));

    [GeneratedRegex("^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex RepoId();

    [GeneratedRegex(@"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex FullName();
}
