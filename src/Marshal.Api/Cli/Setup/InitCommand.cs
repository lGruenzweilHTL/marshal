using System.Globalization;
using Marshal.Abstractions;
using Marshal.Abstractions.Configuration;
using Marshal.Abstractions.Setup;
using Marshal.Core.Configuration;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Core.Configuration.Editing;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// <c>marshal init --out &lt;dir&gt;</c>: asks the setup questions (or reads the answers with <c>--non-interactive</c>), writes
/// <c>compose.yaml</c>, <c>config/</c>, <c>secrets/</c> and <c>update.sh</c>, and validates the result with the startup rules.
/// Runs in a one-shot container, never in a running instance. Exit codes: 0 done, 1 failed (missing answers, invalid result),
/// 2 usage error, 3 an install was changed but part of the answers could not be applied.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
internal sealed class InitCommand(ITerminal terminal, TextReader standardInput, InitEnvironment environment, SetupProbes? probes = null)
{
    private static readonly string _usage = $$"""
        Usage: marshal init [--out <dir>] [--force] [--host-uid <uid>] [--host-gid <gid>] [--from-installer] [--result <file>]
               marshal init --upgrade [--out <dir>] [--host-uid <uid>] [--result <file>] [the host facts below]
               marshal init --non-interactive [--out <dir>] [--answers <file.yaml>] [--<answer> <value>]...
                                               [--secret <name>=@<file> | --secret <name>=-]...
        Answers: language, provider, model-endpoint, fast-model, standard-model, embedding-source (same, bundled or other),
                 embedding-provider, embedding-endpoint, embedding-model, ha-url,
                 reach (lan, domain or proxy), http-port, https-port, public-domain, proxy-location (host, container or machine), proxy-network,
                 proxy-subnet, proxy-address, demo, services (a comma list of: {{string.Join(", ", SetupServices.All.Where(service => !service.Later).Select(service => service.Id))}}),
                 and the answers of each service: {{string.Join(", ", SetupServices.AnswerIds.Select(AnswersPrompter.Options.Name))}}.
                 --public-domain without --reach means --reach domain; with --trusted-proxies (still accepted) it means a proxy
                 on another machine at those addresses.
        Host facts the install script passes (all optional): --host-address <ipv4>, --host-name <name>, --host-timezone <zone>,
                 --gpu yes|no, --free-disk <GB>, --memory <GB>, --used-ports <p,p,...>, --networks <name=subnet,...>,
                 --network-subnet <subnet pinned for the Marshal network>,
                 --host-gid <primary group of the host user: the group of config/, added to the Marshal container>.
        --upgrade: update.sh moves the install to the layout of this version without questions (a LAN install gets HTTPS of its own,
                 an install behind a proxy keeps its settings, an edited compose.yaml is never changed). It makes no backup: update.sh has.
                 Exit code 3 when something is missing (the port is taken, compose.yaml was edited).
        --from-installer: install.sh started the wizard and does the rest, so no next steps are printed.
        --result <file>: writes what install.sh needs after a successful run (ports, links, models) as key=value lines, no secrets.
        Secrets ({{string.Join(", ", SetupWizard.SecretNames)}}) are read from files or standard input, never from options.
        """;

    public int Run(IReadOnlyList<string> args)
    {
        var reporter = new ConsolePrompter(terminal);
        try
        {
            return RunCore(args, reporter);
        }
        catch (OperationCanceledException)
        {
            reporter.Note(SetupNoteKind.Warning, "Cancelled; nothing was written.");
            return 130;
        }
        catch (EndOfStreamException failure)
        {
            reporter.Note(SetupNoteKind.Error, failure.Message);
            return 1;
        }
    }

    private int RunCore(IReadOnlyList<string> args, ConsolePrompter reporter)
    {
        Result<InitOptions> parsed = InitOptions.Parse(args, standardInput);
        if (parsed.IsFailure)
        {
            reporter.Note(SetupNoteKind.Error, parsed.Error.Message);
            terminal.Write(_usage + "\n");
            return 2;
        }

        InitOptions options = parsed.Value;
        reporter.Begin(options.Upgrade ? "Layout of this release" : "Marshal setup");
        AnswersPrompter? answersPrompter = options.NonInteractive ? new AnswersPrompter(options.Answers, options.Secrets, reporter) : null;
        ISetupPrompter prompter = answersPrompter is not null ? answersPrompter : reporter;

        string root = Path.GetFullPath(options.Out);
        if (options.Upgrade)
            return Upgrade(reporter, options, root);

        ExistingInstall? existing = null;
        SetupDraft? initial = null;
        if (SetupStateReader.IsInstall(root))
        {
            Result<ExistingInstall> read = SetupStateReader.Read(root);
            if (read.IsSuccess)
            {
                if (VersionMismatch(read.Value.ImageTag, environment.Version) is { } mismatch)
                {
                    reporter.Note(SetupNoteKind.Error, mismatch);
                    reporter.End("Nothing was changed.");
                    return 1;
                }

                existing = read.Value;
                initial = SetupStateReader.Read(root).Value.Draft;
                initial.Installed = existing.Draft;
                reporter.Note(SetupNoteKind.Info, $"Found a Marshal {existing.ImageTag} install in {root}. The questions start from its settings; what you do not change stays as it is.");
            }
            else if (read.Error.Code == "setup.unreadable")
            {
                reporter.Note(SetupNoteKind.Error, read.Error.Message);
                reporter.End("Nothing was changed.");
                return 1;
            }
        }

        HostFacts host = existing is null ? options.Host : ForThisInstall(options.Host, existing.Draft);
        SetupDraft answers = new SetupWizard(prompter, probes ?? SetupProbes.Create(SetupHttp.Create()), host, initial).Run();
        if (answersPrompter is not null && (answersPrompter.Problems.Count > 0 || answersPrompter.Missing.Count > 0))
        {
            foreach (string problem in answersPrompter.Problems)
                reporter.Note(SetupNoteKind.Error, problem);
            if (answersPrompter.Missing.Count > 0)
                reporter.Note(SetupNoteKind.Error, "Missing answers:");
            foreach (string missing in answersPrompter.Missing)
                reporter.Note(SetupNoteKind.Error, $"  {missing}");
            reporter.End("Nothing was written.");
            return 1;
        }

        if (answersPrompter is not null)
        {
            foreach (string ignored in answersPrompter.Ignored)
                reporter.Note(SetupNoteKind.Warning, $"{ignored} was given but does not apply to these answers, so it is not used.");
        }

        if (existing is not null)
            return ChangeSettings(reporter, options, existing, answers);

        string? updateScript = environment.UpdateScriptPath is { } path ? File.ReadAllText(path) : null;
        Result<IReadOnlyList<SetupFile>> files = new SetupRenderer(new YamlTextPatcher(), environment.ExampleDirectory, environment.TemplatesDirectory).Render(answers, environment.Version, updateScript);
        if (files.IsFailure)
        {
            reporter.Note(SetupNoteKind.Error, files.Error.Message);
            reporter.End("Nothing was written.");
            return 1;
        }

        var writer = new FileSetupWriter(options.Out, options.HostUid, environment.Image, environment.Chown, options.Host.Gid);
        SetupOutcome outcome = new SetupInstaller(writer, prompter, options.Force, new InstallBackup(writer, root, () => DateTime.Now)).Install(files.Value);
        if (outcome.Error is not null)
        {
            reporter.Note(SetupNoteKind.Error, outcome.Error);
            reporter.End("Nothing was written.");
            return 1;
        }

        if (outcome.Backup is not null)
            reporter.Note(SetupNoteKind.Info, $"The files that were replaced are in {outcome.Backup}/.");

        IReadOnlyList<StartupError> errors = new SetupValidator().Validate(Path.GetFullPath(options.Out));
        if (errors.Count > 0)
        {
            foreach (StartupError error in errors)
                reporter.Note(SetupNoteKind.Error, error.ToString());
            reporter.End("The configuration is not valid; fix the keys above, then run marshal init again.");
            return 1;
        }

        Report(reporter, options, answers, outcome);
        InstallResult.Write(options.ResultFile, answers, options.Host.Address, changed: true);
        return 0;
    }

    // The layout of this version for an install of an older one, without questions (design D13).
    private int Upgrade(ConsolePrompter reporter, InitOptions options, string root)
    {
        if (!SetupStateReader.IsInstall(root))
        {
            reporter.Note(SetupNoteKind.Error, $"There is no Marshal install in {root} (compose.yaml and config/marshal.yaml).");
            reporter.End("Nothing was changed.");
            return 1;
        }

        Result<ExistingInstall> read = SetupStateReader.Read(root);
        if (read.IsFailure)
        {
            reporter.Note(SetupNoteKind.Error, read.Error.Message);
            reporter.End("Nothing was changed.");
            return 1;
        }

        ExistingInstall existing = read.Value;
        if (NewerThan(existing.ImageTag, environment.Version))
        {
            reporter.Note(SetupNoteKind.Error, $"The install runs Marshal {existing.ImageTag}, newer than this release ({environment.Version.Split('+')[0]}): it is not upgraded.");
            reporter.End("Nothing was changed.");
            return 1;
        }

        HostFacts host = ForThisInstall(options.Host, existing.Draft);
        InstallUpgrade.Plan plan = InstallUpgrade.Decide(existing, host);
        var writer = new FileSetupWriter(options.Out, options.HostUid, environment.Image, environment.Chown, options.Host.Gid);
        var change = new SetupChange(new YamlTextPatcher(), writer, root, environment.ExampleDirectory, environment.TemplatesDirectory, () => DateTime.Now);
        Result<SetupChangeResult> result = change.Apply(existing, plan.Updated, upgrade: true, layoutVersion: environment.Version.Split('+')[0]);
        if (result.IsFailure)
        {
            reporter.Note(SetupNoteKind.Error, result.Error.Message);
            reporter.End("Nothing was changed.");
            return 1;
        }

        SetupChangeResult outcome = result.Value;
        string https = outcome.ComposeEdited && plan.Https == "on" ? "edited" : plan.Https;
        string layout = outcome.ComposeEdited ? "edited" : outcome.Changed.Count > 0 ? "upgraded" : "current";
        foreach (string changed in outcome.Changed)
            reporter.Note(SetupNoteKind.Info, $"Changed {changed}");
        foreach (string note in outcome.Notes)
            reporter.Note(SetupNoteKind.Warning, note);
        foreach (string problem in outcome.NotApplied)
            reporter.Note(SetupNoteKind.Warning, $"Not applied: {problem}");
        foreach (string warning in plan.Warnings)
            reporter.Note(SetupNoteKind.Warning, warning);
        if (https == "edited")
        {
            reporter.Note(SetupNoteKind.Warning, $"Marshal's own HTTPS is not set up, because it needs the ports of compose.yaml.new. After you merged that file, set these keys in config/marshal.yaml: "
                + $"http.localCertificate to {{ enabled: true, names: [{string.Join(", ", plan.Updated.LocalNames)}], port: {ComposeRenderer.ContainerHttpsPort} }} and notifications.publicUrl to {plan.Updated.PublicUrl}");
        }

        IReadOnlyList<StartupError> errors = outcome.Changed.Count > 0 ? new SetupValidator().Validate(root) : [];
        foreach (StartupError error in errors)
            reporter.Note(SetupNoteKind.Error, error.ToString());
        if (errors.Count > 0)
        {
            reporter.End("The configuration is not valid after the upgrade.");
            return 1;
        }

        // What the links of the result may promise: HTTPS only when it is set up and published.
        SetupDraft shown = ShownLinks(plan, https, root);
        InstallResult.Write(options.ResultFile, shown, options.Host.Address, changed: outcome.Changed.Count > 0, new InstallResult.UpgradeOutcome(layout, https));
        bool missing = outcome.NotApplied.Count > 0 || plan.Warnings.Count > 0 && https != "on" || https == "edited";
        reporter.End(layout == "current" ? "Nothing to upgrade." : missing ? "The layout is upgraded, but part of it is missing (see above)." : "The layout is upgraded.");
        return missing ? 3 : 0;
    }

    // The address browsers open, as far as the install has it: the one just planned, else the one in config/marshal.yaml (an address
    // of Marshal's own HTTPS only when it is set up; behind a proxy whatever the install says).
    private static SetupDraft ShownLinks(InstallUpgrade.Plan plan, string https, string root)
    {
        string configured = (ConfigDocument.Parse(File.ReadAllText(Path.Combine(root, "config", "marshal.yaml"))) ?? ConfigDocument.Empty).Text("notifications.publicUrl");
        bool usable = Uri.TryCreate(configured, UriKind.Absolute, out Uri? url) && (plan.Updated.Reach == "proxy" || (https == "on" && url.Scheme == Uri.UriSchemeHttps));
        string publicUrl = https == "on" && plan.Updated.PublicUrl.Length > 0 ? plan.Updated.PublicUrl : usable ? configured : "";
        return plan.Updated with { LocalCertificate = https == "on", PublicUrl = publicUrl };
    }

    private static bool NewerThan(string installed, string installer) =>
        System.Version.TryParse(installed.Split('-', '+')[0].TrimStart('v'), out System.Version? theirs) && System.Version.TryParse(installer.Split('-', '+')[0].TrimStart('v'), out System.Version? mine) && theirs > mine;

    // A change of settings writes the files of this version: only for an install of the same version (an update changes the image line).
    private static string? VersionMismatch(string installed, string installer)
    {
        static string Plain(string version) => version.Split('+')[0].TrimStart('v');
        if (installed == "latest" || Plain(installed) == Plain(installer))
            return null;

        bool installerIsOlder = System.Version.TryParse(Plain(installer).Split('-')[0], out System.Version? mine) && System.Version.TryParse(Plain(installed).Split('-')[0], out System.Version? theirs) && mine < theirs;
        return installerIsOlder
            ? $"This installer is Marshal {Plain(installer)}, older than the install ({installed}). Run the installer of the matching version (the image ghcr.io/lgruenzweilhtl/marshal:{installed}), or update the installer."
            : $"This install runs Marshal {installed}, this installer is {Plain(installer)}. Run ./update.sh first, then run the installer again: its files and settings are those of this version.";
    }

    // Ports the install itself publishes are not "in use", and its pinned network stays.
    private static HostFacts ForThisInstall(HostFacts host, SetupDraft current)
    {
        HashSet<int> own = [current.HttpPort];
        if (current.LocalCertificate)
            own.Add(current.HttpsPort);
        if (current.CaddyDomain.Length > 0)
            own.UnionWith([80, 443]);
        return host with
        {
            UsedPorts = [.. host.UsedPorts.Where(port => !own.Contains(port))],
            Subnet = current.PinnedSubnet.Length > 0 ? current.PinnedSubnet : host.Subnet,
        };
    }

    private int ChangeSettings(ConsolePrompter reporter, InitOptions options, ExistingInstall existing, SetupDraft answers)
    {
        string root = Path.GetFullPath(options.Out);
        var writer = new FileSetupWriter(options.Out, options.HostUid, environment.Image, environment.Chown, options.Host.Gid);
        var change = new SetupChange(new YamlTextPatcher(), writer, root, environment.ExampleDirectory, environment.TemplatesDirectory, () => DateTime.Now);
        Result<SetupChangeResult> result = change.Apply(existing, answers);
        if (result.IsFailure)
        {
            reporter.Note(SetupNoteKind.Error, result.Error.Message);
            reporter.End("Nothing was changed.");
            return 1;
        }

        SetupChangeResult outcome = result.Value;
        if (outcome.NothingChanged)
        {
            reporter.Note(SetupNoteKind.Info, "Nothing changed: the answers are what this install already has. No file was written.");
            reporter.End("Nothing to do.");
            InstallResult.Write(options.ResultFile, answers, options.Host.Address, changed: false);
            return 0;
        }

        foreach (string changed in outcome.Changed)
            reporter.Note(SetupNoteKind.Info, $"Changed {changed}");
        if (outcome.Backup is not null)
            reporter.Note(SetupNoteKind.Info, $"The files before the change are in {outcome.Backup}/ (compose.yaml and config/).");
        foreach (string note in outcome.Notes)
            reporter.Note(SetupNoteKind.Warning, note);

        IReadOnlyList<StartupError> errors = outcome.Changed.Count > 0 ? new SetupValidator().Validate(root) : [];
        foreach (StartupError error in errors)
            reporter.Note(SetupNoteKind.Error, error.ToString());
        foreach (string problem in outcome.NotApplied)
            reporter.Note(SetupNoteKind.Warning, $"Not applied: {problem}");

        if (errors.Count > 0)
        {
            reporter.End($"The configuration is not valid; fix the keys above or put the files back from {outcome.Backup}/.");
            return 1;
        }

        if (outcome.Changed.Count > 0 && !options.FromInstaller)
        {
            reporter.Note(SetupNoteKind.Info, "To apply the change: docker compose up -d, then docker compose restart marshal (the settings of config/ are read at the start).");
            string[] pull = [.. PullModels(answers).Except(PullModels(existing.Draft))];
            if (pull.Length > 0)
                reporter.Note(SetupNoteKind.Info, $"Pull the new models: {string.Join(" && ", pull.Select(model => $"docker compose exec ollama ollama pull {model}"))}");
        }

        InstallResult.Write(options.ResultFile, answers, options.Host.Address, changed: true);
        if (outcome.NotApplied.Count > 0)
        {
            reporter.End("Part of the answers was not applied (see above).");
            return 3;
        }

        reporter.End("The settings are changed.");
        return 0;
    }

    // The models the Ollama of this install has to have.
    internal static IEnumerable<string> PullModels(SetupDraft a)
    {
        bool chat = a.Provider == "ollama" && ComposeRenderer.IsOllamaService(a.ModelEndpoint);
        bool embedding = ComposeRenderer.IsOllamaService(a.EmbeddingEndpoint);
        return new[] { chat ? a.FastModel : "", chat ? a.StandardModel : "", embedding ? a.EmbeddingModel : "" }.Where(model => model.Length > 0).Distinct();
    }

    private static void Report(ConsolePrompter reporter, InitOptions options, SetupDraft answers, SetupOutcome outcome)
    {
        string full = Path.GetFullPath(options.Out);
        reporter.Note(SetupNoteKind.Info, string.Create(CultureInfo.InvariantCulture, $"Wrote {outcome.Written.Count} files into {full}."));
        if (outcome.Kept.Count > 0)
            reporter.Note(SetupNoteKind.Warning, $"Kept existing files (use --force to replace): {string.Join(", ", outcome.Kept)}");
        foreach (string note in outcome.Notes)
            reporter.Note(SetupNoteKind.Warning, note);

        if (options.FromInstaller)
        {
            reporter.End("The files are written.");
            return;
        }

        reporter.Note(SetupNoteKind.Info, "Next steps:");
        int step = 1;
        reporter.Note(SetupNoteKind.Info, $"  {step++}. Start it from the install folder: docker compose up -d");
        if (answers.ModelEndpoint.Contains("//ollama:", StringComparison.Ordinal) || answers.EmbeddingEndpoint.Contains("//ollama:", StringComparison.Ordinal))
        {
            string[] models = [.. new[] { answers.Provider == "ollama" ? answers.FastModel : "", answers.Provider == "ollama" ? answers.StandardModel : "", answers.EmbeddingModel }.Where(model => model.Length > 0).Distinct()];
            reporter.Note(SetupNoteKind.Info, $"  {step++}. Pull the models: {string.Join(" && ", models.Select(model => $"docker compose exec ollama ollama pull {model}"))}");
        }

        reporter.Note(SetupNoteKind.Info, string.Create(CultureInfo.InvariantCulture, $"  {step++}. Open http://<this host>:{answers.HttpPort}/ and set up the admin account."));
        if (answers.HaUrl.Length > 0)
            reporter.Note(SetupNoteKind.Info, $"  {step}. Connect Home Assistant: https://lgruenzweilhtl.github.io/marshal/getting-started/connect-home-assistant/");
        IReadOnlyList<string> todo = SetupServices.StillToDo(answers);
        if (todo.Count > 0)
        {
            reporter.Note(SetupNoteKind.Info, "Still to do:");
            foreach (string item in todo)
                reporter.Note(SetupNoteKind.Info, $"  - {item}");
        }

        reporter.End("Marshal is set up.");
    }
}

/// <summary>The parsed command line of <c>marshal init</c>.</summary>
internal sealed record InitOptions(string Out, bool NonInteractive, bool Force, int? HostUid, IReadOnlyDictionary<string, string> Answers, IReadOnlyDictionary<string, string> Secrets, HostFacts Host, bool FromInstaller = false, string? ResultFile = null, bool Upgrade = false)
{
    private const string LegacyTrustedProxies = "trusted-proxies";

    public static Result<InitOptions> Parse(IReadOnlyList<string> args, TextReader standardInput)
    {
        string output = ".";
        bool nonInteractive = false;
        bool force = false;
        bool fromInstaller = false;
        bool upgrade = false;
        string? result = null;
        int? hostUid = null;
        string? answersFile = null;
        var fromOptions = new Dictionary<string, string>(StringComparer.Ordinal);
        var secretSpecs = new List<string>();
        var hostOptions = new Dictionary<string, string>(StringComparer.Ordinal);
        var optionNames = SetupWizard.AnswerIds.ToDictionary(AnswersPrompter.Options.Name, id => id, StringComparer.Ordinal);
        HashSet<string> secretOptionNames = [.. SetupWizard.SecretNames.Select(AnswersPrompter.Options.Name)];

        optionNames.Remove(HostOptionOverlap);
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (arg is "--non-interactive")
            {
                nonInteractive = true;
            }
            else if (arg is "--force")
            {
                force = true;
            }
            else if (arg is "--from-installer")
            {
                fromInstaller = true;
            }
            else if (arg is "--upgrade")
            {
                upgrade = true;
            }
            else if (arg is "--out" or "--answers" or "--secret" or "--host-uid" or "--result" or "--" + LegacyTrustedProxies
                || (arg.StartsWith("--", StringComparison.Ordinal) && (HostFacts.OptionNames.Contains(arg[2..]) || optionNames.ContainsKey(arg[2..]))))
            {
                if (i + 1 >= args.Count)
                    return Fail($"{arg} needs a value.");
                string value = args[++i];
                switch (arg)
                {
                    case "--out":
                        output = value;
                        break;
                    case "--answers":
                        answersFile = value;
                        break;
                    case "--result":
                        result = value;
                        break;
                    case "--secret":
                        secretSpecs.Add(value);
                        break;
                    case "--host-uid":
                        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int uid))
                            return Fail("--host-uid needs a user id.");
                        hostUid = uid;
                        break;
                    case "--" + LegacyTrustedProxies:
                        fromOptions[LegacyTrustedProxiesId] = value;
                        break;
                    default:
                        if (HostFacts.OptionNames.Contains(arg[2..]))
                            hostOptions[arg[2..]] = value;
                        else
                            fromOptions[optionNames[arg[2..]]] = value;
                        break;
                }
            }
            else if (arg.StartsWith("--", StringComparison.Ordinal) && secretOptionNames.Contains(arg[2..]))
            {
                return Fail($"{arg} is a secret and is never taken from an option; use --secret {SetupWizard.SecretNames.First(name => AnswersPrompter.Options.Name(name) == arg[2..])}=@<file> or =- for standard input.");
            }
            else
            {
                return Fail($"Unknown option {arg}.");
            }
        }

        Result<HostFacts> host = HostFacts.Parse(hostOptions);
        if (host.IsFailure)
            return Result.Failure<InitOptions>(host.Error);

        // An install as root has no group of its own to share: config/ keeps Marshal's group.
        if (hostUid == 0 || host.Value.Gid == 0)
            host = host.Value with { Gid = null };

        if (upgrade && (nonInteractive || answersFile is not null || fromOptions.Count > 0 || secretSpecs.Count > 0 || force))
            return Fail("--upgrade decides by itself and takes no answers, secrets, --non-interactive or --force; to change settings run marshal init without it.");

        if (!nonInteractive && (answersFile is not null || fromOptions.Count > 0 || secretSpecs.Count > 0))
            return Fail("Answers, an answers file and secrets need --non-interactive.");

        Dictionary<string, string> answers = [];
        if (answersFile is not null)
        {
            Result<Dictionary<string, string>> file = ReadAnswersFile(answersFile);
            if (file.IsFailure)
                return Result.Failure<InitOptions>(file.Error);
            answers = file.Value;
        }

        foreach ((string id, string value) in fromOptions)
            answers[id] = value;
        UpgradeLegacyAnswers(answers);

        Dictionary<string, string> secrets = [];
        bool stdinUsed = false;
        foreach (string spec in secretSpecs)
        {
            int equals = spec.IndexOf('=', StringComparison.Ordinal);
            string name = equals > 0 ? spec[..equals] : spec;
            string source = equals > 0 ? spec[(equals + 1)..] : "";
            if (!SetupWizard.IsSecretName(name))
                return Fail($"Unknown secret '{name}'; the secrets are {string.Join(", ", SetupWizard.SecretNames)}, and the ones named after an item (moonraker_<printer>, caldav_<account>, mcp_<server>).");
            if (source == "-")
            {
                if (stdinUsed)
                    return Fail("Only one secret can be read from standard input.");
                stdinUsed = true;
                secrets[name] = standardInput.ReadToEnd().TrimEnd('\r', '\n');
            }
            else if (source.StartsWith('@') && source.Length > 1)
            {
                if (!File.Exists(source[1..]))
                    return Fail($"The file for secret {name} does not exist.");
                secrets[name] = File.ReadAllText(source[1..]).TrimEnd('\r', '\n');
            }
            else
            {
                return Fail($"--secret {name}=... reads from a file (@<file>) or standard input (-), never a value on the command line.");
            }
        }

        return new InitOptions(output, nonInteractive, force, hostUid, answers, secrets, host.Value, fromInstaller, result, upgrade);

        static Result<InitOptions> Fail(string message) => Result.Failure<InitOptions>(new Error("setup.usage", message, ErrorType.Validation));
    }

    private const string LegacyTrustedProxiesId = "trustedProxies";

    // `--host-address` is a host fact; the answer to the same question is given as hostAddress in the answers file.
    private const string HostOptionOverlap = "host-address";

    // Before 0.3.0 a domain meant "behind my proxy at these addresses". The old answers still work.
    private static void UpgradeLegacyAnswers(Dictionary<string, string> answers)
    {
        // Before 0.3.0 only an Anthropic install had an embedding address, always an Ollama.
        if (answers.TryGetValue("embeddingEndpoint", out string? embedding) && !answers.ContainsKey("embeddingSource"))
            answers["embeddingSource"] = embedding == SetupWizard.OllamaEndpoint ? "bundled" : "other";

        bool proxies = answers.Remove(LegacyTrustedProxiesId, out string? addresses);
        if (answers.ContainsKey("reach") || !answers.ContainsKey("publicDomain"))
            return;

        if (proxies)
        {
            answers["reach"] = "proxy";
            answers["proxyLocation"] = "machine";
            answers["proxyAddress"] = addresses!;
        }
        else
        {
            answers["reach"] = "domain";
        }
    }

    private static Result<Dictionary<string, string>> ReadAnswersFile(string path)
    {
        if (!File.Exists(path))
            return Result.Failure<Dictionary<string, string>>(new Error("setup.usage", $"The answers file {path} does not exist.", ErrorType.Validation));

        try
        {
            YamlStream yaml = YamlText.Load(File.ReadAllText(path));
            var answers = new Dictionary<string, string>(StringComparer.Ordinal);
            if (yaml.Documents.Count == 0)
                return answers;
            if (yaml.Documents[0].RootNode is not YamlMappingNode root)
                return Result.Failure<Dictionary<string, string>>(new Error("setup.usage", "The answers file must be a mapping of answer to value.", ErrorType.Validation));

            foreach ((YamlNode key, YamlNode value) in root.Children)
            {
                string id = ((YamlScalarNode)key).Value ?? "";
                if (SetupWizard.IsSecretName(id))
                    return Result.Failure<Dictionary<string, string>>(new Error("setup.usage", $"{id} is a secret and is never read from the answers file; use --secret {id}=@<file>.", ErrorType.Validation));
                if (!SetupWizard.AnswerIds.Contains(id) && id != LegacyTrustedProxiesId)
                    return Result.Failure<Dictionary<string, string>>(new Error("setup.usage", $"Unknown answer '{id}' in the answers file.", ErrorType.Validation));

                answers[id] = value switch
                {
                    YamlScalarNode scalar => scalar.Value ?? "",
                    YamlSequenceNode sequence => string.Join(",", sequence.Children.OfType<YamlScalarNode>().Select(item => item.Value)),
                    _ => "",
                };
            }

            return answers;
        }
        catch (YamlException failure)
        {
            return Result.Failure<Dictionary<string, string>>(new Error("setup.usage", $"The answers file is not valid YAML (line {failure.Start.Line}).", ErrorType.Validation));
        }
    }
}
