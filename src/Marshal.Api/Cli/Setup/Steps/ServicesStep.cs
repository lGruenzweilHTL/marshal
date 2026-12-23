using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup.Services;

namespace Marshal.Api.Cli.Setup.Steps;

/// <summary>
/// "Connect more services?": every service built into Marshal as a multiple choice, then the questions of each ticked one, each
/// tested once with the clients of the integration. Services that can only be connected later are listed with their link and
/// shown again at the end. Everything that is not here is set up in the web UI or in the docs.
/// </summary>
internal sealed class ServicesStep(SetupProbes probes) : ISetupStep
{
    private const string LaterNote = "Set up later in the web UI or in the docs:";

    public string Id => "services";

    public bool AppliesTo(SetupDraft draft) => !draft.Demo;

    public SetupStepResult Run(SetupDraft draft, ISetupPrompter prompter, bool fromEnd)
    {
        var parts = new List<Func<SetupPart>> { () => Choose(draft, prompter) };
        parts.AddRange(SetupServices.All.Select(service => (Func<SetupPart>)(() => Questions(draft, prompter, service))));
        return SetupFlow.Run(fromEnd, [.. parts]);
    }

    public void Clear(SetupDraft draft)
    {
        foreach (ISetupService service in SetupServices.All)
            SetupServices.Clear(draft, service);
    }

    public IEnumerable<SetupReviewLine> Review(SetupDraft draft)
    {
        ISetupService[] selected = [.. SetupServices.Selected(draft)];
        if (selected.Length == 0)
        {
            yield return new(Id, "More services", "none");
            yield break;
        }

        foreach (ISetupService service in selected)
            yield return new(Id, service.Name, service.Later ? "later" : service.Summary(draft));
    }

    private static SetupPart Choose(SetupDraft draft, ISetupPrompter prompter)
    {
        ISetupService[] offered = [.. SetupServices.Offered(draft)];
        ISetupService[] later = [.. offered.Where(service => service.Later)];
        if (later.Length > 0)
        {
            // One note per service: a single paragraph with five links cannot be read.
            prompter.Note(SetupNoteKind.Info, LaterNote);
            foreach (ISetupService service in later)
                prompter.Note(SetupNoteKind.Info, $"{service.Name}: {service.LaterReason}. {service.DocsUrl}");
        }

        SetupReply<IReadOnlyList<string>> reply = prompter.AskMany(new SetupMultiQuestion("services", "Connect more services?")
        {
            Choices = [.. offered.Select(service => new SetupChoice(service.Id, service.Later ? $"{service.Name} (later: {service.LaterReason})" : service.Name))],
            Selected = [.. draft.Services.Where(id => offered.Any(service => service.Id == id))],
            Hint = "tick what you use; everything else is set up in the web UI",
        });
        if (reply.IsBack)
            return SetupPart.Back;

        HashSet<string> ticked = [.. reply.Value];
        foreach (ISetupService service in SetupServices.All.Where(service => ticked.Contains(service.Id)))
        {
            foreach (string required in service.Requires.Where(id => ticked.Add(id)))
                prompter.Note(SetupNoteKind.Info, $"{service.Name} needs {SetupServices.All.Single(other => other.Id == required).Name}, so it is added.");
        }

        foreach (ISetupService service in SetupServices.All.Where(service => !ticked.Contains(service.Id)))
            SetupServices.Clear(draft, service);
        draft.Services = [.. SetupServices.All.Where(service => ticked.Contains(service.Id)).Select(service => service.Id)];
        return SetupPart.Next;
    }

    private SetupPart Questions(SetupDraft draft, ISetupPrompter prompter, ISetupService service)
    {
        if (service.Later || !draft.Services.Contains(service.Id) || !service.Applies(draft))
            return SetupPart.Skip;

        if (service.Intro(draft) is { } intro)
            prompter.Note(SetupNoteKind.Info, intro);

        ServiceAnswers data = draft.Data(service.Id);
        if (!service.Repeats)
            return RunItem(draft, prompter, service, data) ? SetupPart.Next : SetupPart.Back;

        for (int index = 0; ; index++)
        {
            ServiceAnswers item = index < data.Items.Count ? data.Items[index] : new ServiceAnswers();
            if (!RunItem(draft, prompter, service, item))
                return index == 0 ? SetupPart.Back : SetupPart.Next;
            if (index >= data.Items.Count)
                data.Items.Add(item);

            SetupReply<bool> more = prompter.Confirm($"{service.Id}More", $"Add another to {service.Name}?", index + 1 < data.Items.Count);
            if (more.IsBack || !more.Value)
            {
                data.Items.RemoveRange(index + 1, data.Items.Count - index - 1);
                return SetupPart.Next;
            }
        }
    }

    // Asks the questions of one set of answers, then tests it. False when the operator went back from the first question.
    private bool RunItem(SetupDraft draft, ISetupPrompter prompter, ISetupService service, ServiceAnswers answers)
    {
        ServiceQuestion[] questions = [.. service.Questions];
        var parts = new List<Func<SetupPart>>();
        foreach (ServiceQuestion question in questions)
            parts.Add(() => Ask(draft, prompter, service, answers, question));
        parts.Add(() => Test(draft, prompter, service, answers));
        return SetupFlow.Run(false, [.. parts]) == SetupStepResult.Done;
    }

    private static SetupPart Ask(SetupDraft draft, ISetupPrompter prompter, ISetupService service, ServiceAnswers answers, ServiceQuestion question)
    {
        if (question.When is { } when && !when(answers))
            return SetupPart.Skip;
        if (question.FirstItemOnly && draft.Data(service.Id).Items is { Count: > 0 } items && items[0] != answers)
            return SetupPart.Skip;

        if (question.Kind == ServiceQuestionKind.Secret)
        {
            string name = question.SecretName(answers);
            answers.SecretNames.Add(name);
            return SetupFlow.Secret(prompter, draft, name, question.Text, question.Required);
        }

        var ask = new SetupQuestion(question.Id, question.Text)
        {
            Default = answers.Get(question.Id).Length > 0 ? answers.Get(question.Id) : question.Default,
            Required = question.Required,
            Hint = question.Hint ?? (question.Required ? null : "empty to skip"),
            Validate = value =>
                (question.Kind == ServiceQuestionKind.Url ? Validation.Url(value) : null)
                ?? question.Validate?.Invoke(value)
                ?? question.ValidateAmong?.Invoke(value, [.. draft.Data(service.Id).Items.Where(other => other != answers)]),
        };
        return question.Kind == ServiceQuestionKind.Url
            ? UrlAnswers.Ask(prompter, ask, value => answers.Set(question.Id, value))
            : SetupFlow.Ask(prompter, ask, value => answers.Set(question.Id, value));
    }

    private SetupPart Test(SetupDraft draft, ISetupPrompter prompter, ISetupService service, ServiceAnswers answers)
    {
        if (probes.Http is not { } http)
            return SetupPart.Skip;

        string[] secrets = [.. answers.SecretNames.Select(name => draft.Secrets.GetValueOrDefault(name, ""))];
        string key = SetupProbing.Key(service.Id, [.. answers.Values.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Value), .. secrets]);
        return SetupProbing.Run(prompter, draft, service.Id, key, new ServiceProbe(service, answers, http), _ => { });
    }

    private sealed class ServiceProbe(ISetupService service, ServiceAnswers answers, SetupHttp http) : ISetupProbe
    {
        public Task<ProbeResult> ProbeAsync(SetupDraft draft, CancellationToken cancellationToken) =>
            service.Probe(draft, answers, http, cancellationToken);
    }
}
