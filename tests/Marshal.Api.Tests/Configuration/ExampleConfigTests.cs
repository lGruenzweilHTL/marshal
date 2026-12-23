using System.Collections;
using Marshal.Abstractions;
using Marshal.Abstractions.Mcp;
using Marshal.Abstractions.Maintenance;
using Marshal.Abstractions.Models;
using Marshal.Abstractions.Printers;
using Marshal.Abstractions.Suggestions;
using Marshal.Abstractions.Templates;
using Marshal.Api.Configuration;
using Marshal.Artifacts;
using Marshal.Core.Agent;
using Marshal.Core.AiTasks;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Displays;
using Marshal.Core.Guard;
using Marshal.Core.Mcp;
using Marshal.Core.Models;
using Marshal.Core.Satellites;
using Marshal.Core.Skills;
using Marshal.Core.Templates;
using Marshal.Core.Tools;
using Marshal.Integrations.CalDav;
using Marshal.Plugins.Bundled;
using Marshal.Plugins.Settings;
using Marshal.Tasks.Maintenance;
using Marshal.Tasks.Webhooks;
using Marshal.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Tests.Configuration;

public sealed class ExampleConfigTests
{
    private static readonly string _directory = Path.Combine(RepositoryRoot(), "deploy", "config.example");

    [Theory]
    [InlineData("marshal.yaml")]
    [InlineData("risk.yaml")]
    [InlineData("satellites.yaml")]
    [InlineData("plugins.yaml")]
    [InlineData("tasks/briefing.yaml")]
    [InlineData("tasks/media-available.yaml")]
    public void ExampleFile_HasNoLiteralSecrets(string file)
    {
        Result<IReadOnlyList<ConfigSecretFinding>> scan = new ConfigSecretScanner().Scan(file, File.ReadAllText(Path.Combine(_directory, file)));

        Assert.True(scan.IsSuccess);
        Assert.Empty(scan.Value);
    }

    [Fact]
    public void ExampleRiskAndSatellites_LoadAndValidate()
    {
        using var risk = YamlConfigFile.Load<RiskRulesFile>(Path.Combine(_directory, "risk.yaml"), new ConfigSecretScanner(), RiskRulesFile.Validate, NullLogger.Instance, watch: false);
        using var satellites = YamlConfigFile.Load<SatellitesFile>(Path.Combine(_directory, "satellites.yaml"), new ConfigSecretScanner(), SatellitesFile.Validate, NullLogger.Instance, watch: false);

        Assert.Equal(3, risk.CurrentValue.Risk.Count);
        Assert.Empty(satellites.CurrentValue.Satellites);
        ConfigTextValidation<SatellitesFile> example = satellites.ValidateText(Uncomment(File.ReadAllText(Path.Combine(_directory, "satellites.yaml"))).Replace("satellites: {}", "satellites:", StringComparison.Ordinal));
        Assert.True(example.IsValid, string.Join('\n', example.Errors.Select(error => error.Message)));
        Assert.Equal(["mail.*"], example.Value!.Satellites["assist_satellite.kids_room"].DenyTools);
    }

    [Fact]
    public void ExamplePlugins_AsShippedAndUncommented_LoadAndValidate()
    {
        string text = File.ReadAllText(Path.Combine(_directory, "plugins.yaml"));
        using var plugins = YamlConfigFile.Load<PluginsFile>(Path.Combine(_directory, "plugins.yaml"), new ConfigSecretScanner(), file => PluginsFile.Validate(file, BundledPlugins.ConfiguredIn), NullLogger.Instance, watch: false);

        Assert.Empty(plugins.CurrentValue.Plugins);
        ConfigTextValidation<PluginsFile> example = plugins.ValidateText(Uncomment(text));
        Assert.True(example.IsValid, string.Join('\n', example.Errors.Select(error => error.Message)));
        Assert.NotEmpty(example.Value!.Plugins);
    }

    [Fact]
    public void ExampleMarshalYaml_BindsValidModels()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddMarshalConfiguration(_directory, new Hashtable()).Build();
        ModelRoutingOptions models = configuration.Get<ModelRoutingOptions>() ?? new();

        ValidateOptionsResult result = new ModelRoutingOptionsValidator().Validate(null, models);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.Contains(models.Models.Values, model => model.Tier == Abstractions.Models.ModelTier.Fast);
        Assert.Contains(models.Models.Values, model => model.Tier == Abstractions.Models.ModelTier.Standard);
        Assert.Equal("ollama", models.Embedding?.Provider);
        Assert.Null(configuration["instance:timeZone"]);
    }

    [Fact]
    public void ExampleMarshalYaml_BindsArtifactOptions()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddMarshalConfiguration(_directory, new Hashtable()).Build();
        using ServiceProvider services = new ServiceCollection().AddMarshalArtifacts(configuration, _ => Path.GetTempPath()).BuildServiceProvider();

        ArtifactOptions options = services.GetRequiredService<IOptions<ArtifactOptions>>().Value;

        Assert.Equal((5120, 200, 15), (options.QuotaMb, options.MaxUploadMb, options.SignedLinkMinutes));
    }

    [Fact]
    public void ExampleMarshalYaml_BindsValidDisplayOptions()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddMarshalConfiguration(_directory, new Hashtable()).Build();
        DisplayOptions options = configuration.GetSection("displays").Get<DisplayOptions>() ?? new();

        ValidateOptionsResult result = new DisplayOptionsValidator().Validate(null, options);

        Assert.True(result.Succeeded, result.FailureMessage);
        Assert.Equal(240, options.LinkMinutes);
        Assert.Empty(options.Surfaces);
    }

    [Fact]
    public void ExampleMarshalYaml_BindsWebhookOptions()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddMarshalConfiguration(_directory, new Hashtable()).Build();

        WebhookOptions options = configuration.GetSection("webhooks").Get<WebhookOptions>()!;

        Assert.Equal((60, 60), (options.DebounceSeconds, options.RequestsPerMinute));
        Assert.Contains("hooks:uptime-kuma", File.ReadAllText(Path.Combine(_directory, "marshal.yaml")), StringComparison.Ordinal);
        Assert.Contains("hooks:proxmox", File.ReadAllText(Path.Combine(_directory, "marshal.yaml")), StringComparison.Ordinal);
        Assert.Contains("hooks:seerr", File.ReadAllText(Path.Combine(_directory, "marshal.yaml")), StringComparison.Ordinal);
        Assert.Contains("# media:", File.ReadAllText(Path.Combine(_directory, "marshal.yaml")), StringComparison.Ordinal);
        Assert.Contains("# github:", File.ReadAllText(Path.Combine(_directory, "marshal.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void ExampleMarshalYaml_BindsToolVoiceAndAiTaskOptions()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddMarshalConfiguration(_directory, new Hashtable()).Build();

        ToolsOptions tools = configuration.GetSection("tools").Get<ToolsOptions>()!;
        VoiceOptions voice = configuration.GetSection("voice").Get<VoiceOptions>()!;
        AiTaskOptions aiTasks = configuration.GetSection(AiTaskOptions.Section).Get<AiTaskOptions>()!;

        Assert.Equal(ToolsOptions.DefaultCore, tools.CoreNamespaces);
        Assert.Equal((true, 0.30, 3, 24), (tools.Retrieval.Enabled, tools.Retrieval.Threshold, tools.Retrieval.MaxPerTurn, tools.Retrieval.MinTools));
        Assert.Equal(700, voice.FillerThresholdMs);
        Assert.Equal((60, 4, 10_485_760), (aiTasks.TimeoutSeconds, aiTasks.MaxAttachments, aiTasks.MaxAttachmentBytes));
    }

    [Fact]
    public void ExampleConfig_DocumentsMusicSpeakers()
    {
        string marshal = File.ReadAllText(Path.Combine(_directory, "marshal.yaml"));

        Assert.Contains("# music:", marshal, StringComparison.Ordinal);
        Assert.Contains("#   speakers:", marshal, StringComparison.Ordinal);
        Assert.Contains("Assist", marshal[marshal.IndexOf("# music:", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Contains("# speaker: kitchen", File.ReadAllText(Path.Combine(_directory, "satellites.yaml")), StringComparison.Ordinal);
    }

    [Fact]
    public void ExampleConfig_CalDavBlockUncommented_BindsAndValidates()
    {
        string[] lines = File.ReadAllLines(Path.Combine(_directory, "marshal.yaml"));
        int start = Array.IndexOf(lines, "# calendar:");
        string[] block = [.. lines.Skip(start).TakeWhile(line => line.StartsWith('#') && (line == "# calendar:" || line.StartsWith("#   ", StringComparison.Ordinal))).Select(line => line[2..])];
        string directory = Directory.CreateTempSubdirectory("marshal-caldav-example").FullName;
        try
        {
            File.WriteAllLines(Path.Combine(directory, "marshal.yaml"), block);
            IConfiguration configuration = new ConfigurationBuilder().AddMarshalConfiguration(directory, new Hashtable()).Build();
            var services = new ServiceCollection();
            services.AddMarshalCalDav(configuration);

            CalDavOptions options = services.BuildServiceProvider().GetRequiredService<IOptions<CalDavOptions>>().Value;

            Assert.Equal(["icloud", "nextcloud"], options.Accounts.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(["personal", "family"], options.Accounts["nextcloud"].Calendars);
            Assert.Equal(5, options.Accounts["nextcloud"].PollMinutes);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExampleConfig_MaintenanceItemsAndSuggestionsUncommented_BindAndValidate()
    {
        // Uncomment the item block inside `maintenance` and the whole `suggestions` block.
        string[] lines = [.. File.ReadAllLines(Path.Combine(_directory, "marshal.yaml"))
            .Select(line => line.StartsWith("  # ", StringComparison.Ordinal) && !line.StartsWith("  # Usage", StringComparison.Ordinal) ? "  " + line[4..] : line)
            .Select(line => line == "# suggestions:" || line.StartsWith("#   ", StringComparison.Ordinal) && !line.StartsWith("#   - ", StringComparison.Ordinal) ? line[2..] : line)];
        int start = Array.FindIndex(lines, line => line.StartsWith("maintenance:", StringComparison.Ordinal));
        int suggestions = Array.IndexOf(lines, "suggestions:");
        string[] block =
        [
            .. lines.Skip(start).TakeWhile((line, index) => index == 0 || line.StartsWith(' ')),
            .. lines.Skip(suggestions).TakeWhile((line, index) => index == 0 || line.StartsWith(' ')),
        ];
        string directory = Directory.CreateTempSubdirectory("marshal-maintenance-example").FullName;
        try
        {
            File.WriteAllLines(Path.Combine(directory, "marshal.yaml"), block);
            IConfiguration configuration = new ConfigurationBuilder().AddMarshalConfiguration(directory, new Hashtable()).Build();
            MaintenanceOptions maintenance = configuration.GetSection("maintenance").Get<MaintenanceOptions>()!;
            SuggestionOptions options = configuration.GetSection(SuggestionOptions.Section).Get<SuggestionOptions>()!;

            Assert.Equal(["dishwasher_filter", "voron_nozzle"], maintenance.Items.Keys.Order(StringComparer.Ordinal));
            Assert.Equal((MaintenanceMetric.PrintHours, 300m, 20m), (maintenance.Items["voron_nozzle"].Source.Metric, maintenance.Items["voron_nozzle"].Every, maintenance.Items["voron_nozzle"].WarnBefore));
            Assert.True(new MaintenanceOptionsValidator([new OnePrinter()]).Validate(null, maintenance).Succeeded);
            Assert.Null(options.Validate());
            Assert.Equal(["energy_anomaly", "maintenance_counter", "window_rain"], options.Detectors.Keys.Order(StringComparer.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ExampleMcpServerSkillAndTemplate_LoadWithoutErrors()
    {
        var scanner = new ConfigSecretScanner();
        using var servers = new YamlMcpServerCatalog(Path.Combine(_directory, "mcp"), scanner, new FakeSecretStore(), NullLogger<YamlMcpServerCatalog>.Instance, watch: false);
        using var skills = new FileSkillCatalog(Path.Combine(_directory, "skills"), null, "skills/**/*", scanner, NullLogger<FileSkillCatalog>.Instance);
        using var templates = new FileTemplateCatalog(Path.Combine(_directory, "templates"), null, "templates/*.md", scanner, NullLogger<FileTemplateCatalog>.Instance);

        Assert.Empty(servers.Errors);
        McpServerDefinition ha = Assert.Single(servers.Servers);
        Assert.Equal(("ha", "ha_token"), (ha.Namespace, ha.AuthTokenSecret?.Value));
        Assert.StartsWith("Home control:", ha.Description, StringComparison.Ordinal);
        Assert.True(ha.PinTools);
        Assert.Empty(skills.Errors);
        Assert.NotEmpty(skills.Skills);
        Assert.Empty(templates.Errors);
        Assert.Contains(templates.Templates, template => template.Name != AgentTemplate.DefaultName);
    }

    [Fact]
    public void RssDigestSkillAndScorerTemplate_LoadAndPassTheSecretScanner()
    {
        var scanner = new ConfigSecretScanner();
        using var skills = new FileSkillCatalog(Path.Combine(_directory, "skills"), null, "skills/**/*", scanner, NullLogger<FileSkillCatalog>.Instance);
        using var templates = new FileTemplateCatalog(Path.Combine(_directory, "templates"), null, "templates/*.md", scanner, NullLogger<FileTemplateCatalog>.Instance);

        Assert.Empty(skills.Errors);
        Assert.Empty(templates.Errors);
        Abstractions.Skills.Skill digest = Assert.Single(skills.Skills, skill => skill.Name == "rss-digest");
        Assert.Contains("agent_delegate", digest.Body, StringComparison.Ordinal);
        Assert.Contains("rss-scorer", digest.Body, StringComparison.Ordinal);
        AgentTemplate scorer = Assert.Single(templates.Templates, template => template.Name == "rss-scorer");
        Assert.Equal(Abstractions.Models.ModelTier.Fast, scorer.ModelTier);
        Assert.Empty(scorer.Tools);
    }

    [Fact]
    public void BriefingTemplateAndFormatSkill_Load_TemplateUsesBothSkills()
    {
        var scanner = new ConfigSecretScanner();
        using var skills = new FileSkillCatalog(Path.Combine(_directory, "skills"), null, "skills/**/*", scanner, NullLogger<FileSkillCatalog>.Instance);
        using var templates = new FileTemplateCatalog(Path.Combine(_directory, "templates"), null, "templates/*.md", scanner, NullLogger<FileTemplateCatalog>.Instance);

        Assert.Empty(skills.Errors);
        Assert.Empty(templates.Errors);
        Abstractions.Skills.Skill format = Assert.Single(skills.Skills, skill => skill.Name == "briefing-format");
        Assert.Contains("60 to 90 seconds", format.Body, StringComparison.Ordinal);
        AgentTemplate briefing = Assert.Single(templates.Templates, template => template.Name == "briefing");
        Assert.Equal(["briefing-format", "rss-digest"], briefing.Skills);
        Assert.Contains("rss.mark_read", briefing.Tools);
        Assert.Contains("system.health", briefing.Tools);
        Assert.Contains("system_health", format.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void AiTaskTemplate_Loads_ReplacesTheBuiltInWithReadOnlyTools()
    {
        using var templates = new FileTemplateCatalog(Path.Combine(_directory, "templates"), null, "templates/*.md", new ConfigSecretScanner(), NullLogger<FileTemplateCatalog>.Instance);

        Assert.Empty(templates.Errors);
        AgentTemplate aiTask = Assert.Single(templates.Templates, template => template.Name == AgentTemplate.AiTaskName);
        Assert.NotEqual(AgentTemplate.BuiltInAiTask, aiTask);
        Assert.Equal(["calendar.list_events", "printer.status", "memory.recall"], aiTask.Tools);
        Assert.Equal(ModelTier.Fast, aiTask.ModelTier);
    }

    // The example block starts with "#  sunshade:"; the header comments have one space after the hash.
    private static string Uncomment(string text) =>
        string.Join('\n', text.Replace("plugins: {}", "plugins:", StringComparison.Ordinal).Split('\n').Select(line => line.StartsWith("#  ", StringComparison.Ordinal) ? line[1..] : line));

    private static string RepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Marshal.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private sealed class OnePrinter : IPrinterDirectory
    {
        public IReadOnlyList<PrinterInfo> Printers { get; } = [new("voron", [])];

        public Result<PrinterInfo> Resolve(string? printer) => Printers[0];
    }
}
