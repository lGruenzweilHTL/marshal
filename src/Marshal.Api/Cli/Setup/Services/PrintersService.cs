using System.Text.RegularExpressions;
using Marshal.Core.Configuration.Editing;
using Marshal.Integrations.Moonraker;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Cli.Setup.Services;

/// <summary>
/// 3D printers through Moonraker, as many as the operator has. The test asks the printer's job queue with the client of the
/// printer tools. The macro allowlist, the webcam and the power switch are set in the web UI: they name devices of the printer.
/// </summary>
internal sealed partial class PrintersService : ISetupService
{
    public string Id => "printers";

    public string Name => "3D printers (Moonraker)";

    public string DocsUrl => Docs.Page("guides/integrations/printers-moonraker");

    public IReadOnlyList<string> ConfigKeys => ["printers", "printerSnapshots"];

    public bool Later => false;

    public bool Repeats => true;

    public IReadOnlyList<ServiceQuestion> Questions { get; } =
    [
        new("printerName", "Printer name") { Required = true, Default = "printer", Hint = "letters, digits, - and _; the model uses this name", Validate = ValidateName },
        new("printerUrl", "Moonraker URL") { Kind = ServiceQuestionKind.Url, Required = true, Hint = "for example http://voron.lan:7125" },
        new("moonraker_key", "Moonraker API key (empty when Moonraker needs none)") { Kind = ServiceQuestionKind.Secret, SecretBase = "moonraker_", SecretSuffixKey = "printerName" },
    ];

    public IReadOnlyList<YamlPatchOperation> Operations(SetupDraft draft) =>
    [
        new YamlSetOperation("printers", draft.Data(Id).Items.Select(item => Printer(draft, item)).ToList()),
    ];

    public async Task<ProbeResult> Probe(SetupDraft draft, ServiceAnswers answers, SetupHttp http, CancellationToken cancellationToken)
    {
        string name = answers.Get("printerName");
        var config = new PrinterConfig
        {
            Name = name,
            Url = new Uri(answers.Get("printerUrl")),
            ApiKey = draft.Secrets.GetValueOrDefault(SecretOf(answers), ""),
        };
        var client = new MoonrakerPrinterClient(Options.Create(new PrinterOptions { Printers = [config] }), ServiceClients.Factory(http));
        return ServiceClients.From(await client.GetQueueAsync(name, cancellationToken), $"The printer {name}");
    }

    public IReadOnlyList<string> OwnedPaths => ["printers"];

    public bool Read(ConfigDocument config, string root, SetupDraft draft)
    {
        ServiceAnswers data = draft.Data(Id);
        foreach (ConfigDocument printer in config.Items("printers"))
        {
            var item = new ServiceAnswers();
            item.Set("printerName", printer.Text("name"));
            item.Set("printerUrl", printer.Text("url"));
            ServiceInput.UseSecret(draft, item, printer.Text("apiKeySecret"));
            data.Items.Add(item);
        }

        return data.Items.Count > 0;
    }

    public string Summary(SetupDraft draft) => string.Join(", ", draft.Data(Id).Items.Select(item => item.Get("printerName")));

    private static Dictionary<string, object?> Printer(SetupDraft draft, ServiceAnswers item)
    {
        var printer = new Dictionary<string, object?> { ["name"] = item.Get("printerName"), ["url"] = item.Get("printerUrl") };
        if (draft.Secrets.ContainsKey(SecretOf(item)))
            printer["apiKeySecret"] = SecretOf(item);
        return printer;
    }

    private static string SecretOf(ServiceAnswers item) => new ServiceQuestion("", "") { SecretBase = "moonraker_", SecretSuffixKey = "printerName" }.SecretName(item);

    private static string? ValidateName(string value) =>
        PrinterName().IsMatch(value) ? null : "A printer name has letters, digits, '-' or '_'.";

    [GeneratedRegex("^[A-Za-z0-9_-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PrinterName();
}
