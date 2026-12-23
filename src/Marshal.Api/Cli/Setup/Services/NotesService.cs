using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// Notes from a git repository, mirrored read-only. Not tested: cloning is the job of the running instance (a clone in the
/// setup container would need the credentials and git there), so a wrong address shows up in the notes sync status.
/// </summary>
internal sealed class NotesService : ISetupService
{
    public const string CredentialSecret = "notes_token";

    public string Id => "notes";

    public string Name => "Notes (git repository)";

    public string DocsUrl => Docs.Page("guides/integrations/notes");

    public IReadOnlyList<string> ConfigKeys => ["notes"];

    public bool Later => false;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("notesRemote", "Git address of the notes repository") { Required = true, Hint = "for example https://git.example.com/me/notes.git" },
        new("notesBranch", "Branch") { Default = "main", Required = true },
        new("notes_token", "Access token (https) or deploy key, empty for a public repository") { Kind = ServiceQuestionKind.Secret, SecretBase = CredentialSecret },
    ];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft)
    {
        ServiceAnswers a = draft.Data(Id);
        List<YamlPatchOperation> operations =
        [
            new YamlSetOperation("notes.remote", a.Get("notesRemote")),
            new YamlSetOperation("notes.branch", a.Get("notesBranch")),
        ];
        if (draft.Secrets.ContainsKey(CredentialSecret))
            operations.Add(new YamlSetOperation("notes.credentialSecret", CredentialSecret));
        return operations;
    }

    public IReadOnlyList<string> OwnedPaths => ["notes"];

    public bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        if (!config.Has("notes.remote"))
            return false;

        ServiceAnswers data = draft.Data(Id);
        data.Set("notesRemote", config.Text("notes.remote"));
        data.Set("notesBranch", config.Text("notes.branch").Length > 0 ? config.Text("notes.branch") : "main");
        ServiceInput.UseSecret(draft, data, config.Text("notes.credentialSecret"));
        return true;
    }

    public string Summary(SetupDraft draft) => $"{draft.Data(Id).Get("notesRemote")} ({draft.Data(Id).Get("notesBranch")})";
}
