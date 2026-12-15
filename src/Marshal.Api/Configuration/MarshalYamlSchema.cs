using System.Text.Json.Nodes;
using Marshal.Abstractions.Suggestions;
using Marshal.Api.Auth;
using Marshal.Api.Hosting;
using Marshal.Artifacts;
using Marshal.Core.Agent;
using Marshal.Core.AiTasks;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Displays;
using Marshal.Core.Guard;
using Marshal.Core.Identity;
using Marshal.Core.Models;
using Marshal.Core.Music;
using Marshal.Core.Recording;
using Marshal.Core.Tools;
using Marshal.Data.Conversations;
using Marshal.Demo;
using Marshal.Integrations.CalDav;
using Marshal.Integrations.FreshRss;
using Marshal.Integrations.GitHub;
using Marshal.Integrations.HomeAssistant;
using Marshal.Integrations.Mail.Credentials;
using Marshal.Integrations.Media;
using Marshal.Integrations.Moonraker;
using Marshal.Integrations.Notes;
using Marshal.Integrations.Proxmox;
using Marshal.Integrations.Web;
using Marshal.Memory;
using Marshal.Tasks;
using Marshal.Tasks.Executors;
using Marshal.Tasks.Maintenance;
using Marshal.Tasks.Notifications;
using Marshal.Tasks.Webhooks;

namespace Marshal.Api.Configuration;

/// <summary>
/// JSON Schema of <c>marshal.yaml</c> for the form view: one property per configuration section, built from the options
/// class each section binds (the same sections the services register), every section marked <c>restartRequired</c>.
/// </summary>
internal static class MarshalYamlSchema
{
    // Sections with a path are bound with GetSection(path); a null path binds the root (the type's properties are top-level keys).
    private static readonly ConfigSchemaSection[] _sections =
    [
        new("paths", typeof(PathsOptions)),
        new("owner", typeof(OwnerOptions)),
        new("instance", typeof(InstanceOptions)),
        new("http", typeof(HttpOptions)),
        new("auth", typeof(AuthOptions)),
        new("agent", typeof(AgentOptions)),
        new("confirmation", typeof(ConfirmationOptions)),
        new("tools", typeof(ToolsOptions)),
        new("voice", typeof(VoiceOptions)),
        new("aiTasks", typeof(AiTaskOptions)),
        new("sessions", typeof(Marshal.Core.Sessions.SessionOptions)),
        new("displays", typeof(DisplayOptions)),
        new("music", typeof(MusicOptions)),
        new("configEditing", typeof(ConfigEditingOptions)),
        new("telemetry", typeof(TelemetryOptions)),
        new("recording", typeof(RecordingOptions)),
        new(null, typeof(ModelRoutingOptions)),
        new("memory", typeof(MemoryOptions)),
        new("ha", typeof(HomeAssistantOptions)),
        new(null, typeof(PrinterOptions)),
        new("oauth", typeof(MailOAuthOptions)),
        new("calendar:caldav", typeof(CalDavOptions)),
        new("freshrss", typeof(FreshRssOptions)),
        new("web:searxng", typeof(SearxngOptions)),
        new("github", typeof(GitHubOptions)),
        new("proxmox", typeof(ProxmoxOptions)),
        new("media", typeof(MediaOptions)),
        new("notes", typeof(NotesOptions)),
        new("artifacts", typeof(ArtifactOptions)),
        new("tasks", typeof(TaskOptions)),
        new("notifications", typeof(NotificationOptions)),
        new("suggestions", typeof(SuggestionOptions)),
        new("executors", typeof(ExecutorOptions)),
        new("maintenance", typeof(MaintenanceOptions)),
        new("webhooks", typeof(WebhookOptions)),
        new("demo", typeof(DemoOptions)),
    ];

    public static JsonNode Create() => ConfigSchema.Compose(_sections, restartRequired: true);
}
