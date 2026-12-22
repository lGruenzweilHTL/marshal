using System.Net;
using System.Collections;
using Marshal.Api.Apps;
using Marshal.Api.Approvals;
using Marshal.Api.AiTasks;
using Marshal.Api.Artifacts;
using Marshal.Api.Auth;
using Marshal.Api.Configuration;
using Marshal.Api.Conversation;
using Marshal.Api.Displays;
using Marshal.Api.Evals;
using Marshal.Api.Executors;
using Marshal.Api.Health;
using Marshal.Api.Hooks;
using Marshal.Api.LiveEvents;
using Marshal.Api.Mail;
using Marshal.Api.Maintenance;
using Marshal.Api.McpServer;
using Marshal.Api.Notifications;
using Marshal.Api.Problems;
using Marshal.Api.Memory;
using Marshal.Api.Music;
using Marshal.Api.Printers;
using Marshal.Api.Proposals;
using Marshal.Api.Runs;
using Marshal.Api.Security;
using Marshal.Api.Tls;
using Marshal.Api.Stats;
using Marshal.Api.Suggestions;
using Marshal.Api.Tasks;
using Marshal.Api.Versioning;
using Marshal.Artifacts;
using Marshal.Core;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Configuration;
using Marshal.Data;
using Marshal.Demo;
using Marshal.Integrations.CalDav;
using Marshal.Integrations.FreshRss;
using Marshal.Integrations.Web;
using Marshal.Integrations.GitHub;
using Marshal.Integrations.HomeAssistant;
using Marshal.Integrations.Mail;
using Marshal.Integrations.Media;
using Marshal.Integrations.Moonraker;
using Marshal.Integrations.Notes;
using Marshal.Memory;
using Marshal.Plugins;
using Marshal.Tasks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Hosting;

/// <summary>
/// Composition root of the web host.
/// </summary>
public static class MarshalApp
{
    /// <summary>Environment variable holding the config directory (read before configuration exists).</summary>
    public const string ConfigDirectoryVariable = "MARSHAL__Paths__Config";

    /// <summary>
    /// The plain HTTP listener of <c>http.urls</c>, and, with <c>http.localCertificate.enabled</c>, one HTTPS listener whose
    /// certificate Kestrel asks the store for on every connection (so a renewal needs no restart). With the feature off,
    /// nothing is added.
    /// </summary>
    private static void ConfigureListeners(WebApplicationBuilder builder)
    {
        string urls = builder.Configuration["http:urls"] ?? new HttpOptions().Urls;
        LocalCertificateOptions local = builder.Configuration.GetSection("http:localCertificate").Get<LocalCertificateOptions>() ?? new LocalCertificateOptions();
        if (local.Enabled)
        {
            urls = $"{urls};https://0.0.0.0:{local.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.ConfigureHttpsDefaults(https =>
                https.ServerCertificateSelector = (_, _) => kestrel.ApplicationServices.GetRequiredService<ILocalCertificateSource>().Current));
        }

        builder.WebHost.UseUrls(urls);
    }

    public static WebApplication Create(string[] args, IDictionary environment)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddMarshalConfiguration(environment[ConfigDirectoryVariable] as string ?? "/config", environment);
        ConfigureListeners(builder);

        AddMarshalServices(builder.Services, builder.Configuration, environment);
        // The startup snapshot of marshal.yaml: taken now, before anything can edit the file.
        builder.Services.AddSingleton<IConfigValueSources>(new ConfigurationRootValueSources(environment[ConfigDirectoryVariable] as string ?? "/config", environment));

        WebApplication app = builder.Build();
        // Bound directly: reading the validated options here would fail before the configuration stage can report the key.
        HttpOptions http = app.Configuration.GetSection("http").Get<HttpOptions>() ?? new HttpOptions();
        if (http.TrustForwardedHeaders)
        {
            var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost };
            // The defaults stay: only loopback (a proxy on the same host, the Vite dev server) is trusted, plus http.trustedProxies.
            foreach (string entry in http.TrustedProxies)
            {
                if (!HttpOptionsValidator.TryParse(entry, out System.Net.IPNetwork network, out IPAddress? address))
                    continue;
                if (address is not null)
                    forwarded.KnownProxies.Add(address);
                else
                    forwarded.KnownIPNetworks.Add(network);
            }

            app.UseMiddleware<ForwardedHeadersObserverMiddleware>(forwarded);
            app.UseForwardedHeaders(forwarded);
        }

        // Unhandled exceptions become a `server.unexpected` problem (UnexpectedProblems) and are logged with the trace id.
        app.UseExceptionHandler();
        // Empty 400/401/403/405/415 responses get a problem body with a stable code.
        app.UseStatusCodePages(UnexpectedProblems.WriteStatusCodeAsync);
        app.UseSecurityHeaders();
        string? pathBase = http.PathBase;
        if (!string.IsNullOrWhiteSpace(pathBase))
            app.UsePathBase(pathBase);

        app.UseSpaAssets();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<AntiforgeryValidationMiddleware>();
        app.UseMiddleware<OwnerContextMiddleware>();

        app.MapMarshalHealth();
        app.MapVersionDiscovery();
        app.MapOpenApi().WithDocumentPerVersion().AllowAnonymous();

        Asp.Versioning.Builder.IVersionedEndpointRouteBuilder api = app.NewVersionedApi("Marshal");
        RouteGroupBuilder v1 = api.MapGroup("/api/v{version:apiVersion}").HasApiVersion(ApiVersions.V1);
        v1.MapAuthEndpoints();
        v1.MapLocalAuthEndpoints();
        v1.MapMeEndpoints();
        v1.MapTokenEndpoints();
        v1.MapSecretEndpoints();
        v1.MapPreferencesEndpoints();
        v1.MapLiveEventEndpoints();
        v1.MapRunEndpoints();
        v1.MapStatsEndpoints();
        v1.MapEvalEndpoints();
        v1.MapSystemEndpoints();
        v1.MapConfigEndpoints();
        v1.MapMemoryEndpoints();
        v1.MapPrinterEndpoints();
        v1.MapMusicEndpoints();
        v1.MapAppEndpoints();
        v1.MapMailAccountEndpoints();
        v1.MapConversationEndpoints();
        v1.MapConversationHistoryEndpoints();
        v1.MapApprovalEndpoints();
        v1.MapTaskEndpoints();
        v1.MapNotificationEndpoints();
        v1.MapProposalEndpoints();
        v1.MapSuggestionEndpoints();
        v1.MapMaintenanceEndpoints();
        v1.MapExecutorCallbackEndpoints();
        v1.MapArtifactEndpoints();
        v1.MapAiTaskEndpoints();
        v1.MapDisplayEndpoints();
        v1.MapHookEndpoints();
        app.MapMailOAuthCallback();
        app.MapMarshalMcp();
        app.MapMcpAppHtml();
        app.MapSpaFallback();
        return app;
    }

    /// <summary>
    /// Every service registration of the host. Shared with the check of a candidate <c>marshal.yaml</c>, which builds a throwaway
    /// container (never started) over a configuration made from the candidate text, so both see the same options validation.
    /// </summary>
    internal static void AddMarshalServices(IServiceCollection services, IConfiguration configuration, IDictionary environment)
    {
        services.AddMarshalCore(configuration, environment);
        services.AddMarshalPlugins(configuration);
        services.AddMarshalHomeAssistant(configuration);
        services.AddMarshalMemory(configuration);
        services.AddMarshalPrinters(configuration, SnapshotDirectory);
        services.AddMarshalMail(configuration);
        services.AddMarshalCalDav(configuration);
        services.AddMarshalFreshRss(configuration);
        services.AddMarshalWeb(configuration);
        services.AddMarshalGitHub(configuration);
        services.AddMarshalMedia(configuration);
        services.AddMarshalNotes(configuration, NotesDirectory);
        services.AddMarshalArtifacts(configuration, ArtifactDirectory);
        services.AddMarshalTasks(configuration);
        services.AddMarshalData(configuration, ConnectionString);
        services.AddMarshalApi(configuration);
        // Last: demo mode replaces the registrations of unconfigured integrations.
        services.AddMarshalDemo(configuration);
        services.AddDemoMaintenanceItem();
        services.AddSingleton(new ProcessEnvironment(environment));
    }

    internal static string SnapshotDirectory(IServiceProvider services) =>
        Path.Combine(services.GetRequiredService<IOptions<PathsOptions>>().Value.Data, "snapshots");

    internal static string ArtifactDirectory(IServiceProvider services) =>
        Path.Combine(services.GetRequiredService<IOptions<PathsOptions>>().Value.Data, "artifacts");

    internal static string NotesDirectory(IServiceProvider services) =>
        Path.Combine(services.GetRequiredService<IOptions<PathsOptions>>().Value.Data, "notes");

    internal static string ConnectionString(IServiceProvider services) =>
        $"Data Source={Path.Combine(services.GetRequiredService<IOptions<PathsOptions>>().Value.Data, "marshal.db")}";
}
