using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>The language of the owner's account.</summary>
internal sealed class LanguageStep : ISetupStep
{
    private static readonly SetupChoice[] _languages = [new("en", "English"), new("de", "Deutsch")];

    public string Id => "language";

    public bool AppliesTo(SetupDraft draft) => true;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd) =>
        SetupFlow.Run(fromEnd, () => SetupFlow.Ask(prompter, new SetupQuestion("language", "Language") { Choices = _languages, Default = draft.Language }, value => draft.Language = value));

    public void Clear(SetupDraft draft)
    {
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft) =>
        [new(Id, "Language", _languages.First(choice => choice.Value == draft.Language).Label)];
}
