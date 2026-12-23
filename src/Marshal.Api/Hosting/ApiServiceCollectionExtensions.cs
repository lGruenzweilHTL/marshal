using System.Text.Json;
using System.Text.Json.Serialization;
using Asp.Versioning;
using Marshal.Abstractions.Tokens;
using Marshal.Abstractions;
using Marshal.Abstractions.LiveEvents;
using Marshal.Abstractions.Memory;
using Marshal.Abstractions.Printers;
using Marshal.Api.Auth;
using Marshal.Abstractions.Health;
using Marshal.Api.Health;
using Marshal.Api.Hooks;
using Marshal.Api.Tls;
using Marshal.Api.Mail;
using Marshal.Api.McpServer;
using Marshal.Api.Models;
using Marshal.Api.Printers;
using Marshal.Api.Problems;
using Marshal.Api.Versioning;
using Marshal.Api.Configuration;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Mcp;
using Marshal.Core.Models;
using Marshal.Core.Recording;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using OpenTelemetry;
using OpenTelemetry.Resources;

namespace Marshal.Api.Hosting;

/// <summary>
/// Registers the HTTP host: versioned API, OpenAPI, token authentication, health, providers, startup checks.
/// </summary>
public static class ApiServiceCollectionExtensions
{
    public static IServiceCollection AddMarshalApi(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HttpOptions>().Bind(configuration.GetSection("http")).ValidateOnStart();
        services.AddSingleton<IValidateOptions<HttpOptions>, HttpOptionsValidator>();
        if (configuration.GetValue<bool>("http:localCertificate:enabled"))
        {
            services.AddSingleton<LocalCertificateStore>();
            services.AddSingleton<ILocalCertificateSource>(provider => provider.GetRequiredService<LocalCertificateStore>());
            services.AddHostedService<LocalCertificateRenewal>();
        }

        services.AddSingleton<IForwardedHeadersObserver, ForwardedHeadersObserver>();
        services.AddSingleton<IValidateOptions<Marshal.Core.Recording.TelemetryOptions>, TelemetryOptionsValidator>();
        services.AddSingleton<IHealthWarningProvider, LoginProviderWarnings>();
        services.AddSingleton<IHealthWarningProvider, ModelWarnings>();
        services.AddHttpClient(Marshal.Api.Models.HttpModelCatalogProbe.ClientName);
        services.AddSingleton<Marshal.Core.Models.IModelCatalogProbe, Marshal.Api.Models.HttpModelCatalogProbe>();
        services.AddSingleton<Marshal.Api.Cli.Checks.IInstanceCheckSource, Marshal.Api.Cli.Checks.ModelCheckSource>();
        services.AddSingleton<Marshal.Api.Cli.Checks.IInstanceCheckSource, Marshal.Api.Cli.Checks.ServiceCheckSource>();
        services.AddSingleton<IHealthWarningProvider, ModelAvailabilityWarnings>();
        services.AddSingleton<HookRateLimiter>();
        services.AddOptions<OwnerOptions>().Bind(configuration.GetSection("owner")).ValidateAttributes().ValidateOnStart();

        // The main file's kind: candidate text is checked against the environment variables the host started with.
        services.AddSingleton<IConfigFileKind>(provider => new MarshalYamlFileKind(provider.GetRequiredService<IConfigSecretScanner>(), provider.GetRequiredService<ProcessEnvironment>().Variables));

        services.AddSingleton<IConfigDemoMode, DemoConfigMode>();
        services.AddSingleton<IConfigEditor>(provider => new ConfigEditor(
            provider.GetRequiredService<IConfigFileStore>(),
            provider.GetRequiredService<IConfigHistory>(),
            provider.GetServices<IConfigFileKind>(),
            provider.GetRequiredService<IYamlPatcher>(),
            provider.GetRequiredService<Abstractions.Audit.IAuditLog>(),
            provider.GetRequiredService<IConfigDemoMode>(),
            provider.GetRequiredService<IConfigSecretScanner>()));

        services.AddSingleton<Stats.IStatsReader, Stats.StatsReader>();
        services.AddSingleton<ApiSnapshotLinks>();
        services.AddSingleton<ISnapshotLinks>(provider => provider.GetRequiredService<ApiSnapshotLinks>());
        services.AddSingleton<Artifacts.ApiArtifactLinks>();
        services.AddSingleton<Abstractions.Artifacts.IArtifactLinks>(provider => provider.GetRequiredService<Artifacts.ApiArtifactLinks>());
        services.AddSingleton<Displays.ApiDisplayLinks>();
        services.AddSingleton<Abstractions.Artifacts.IDisplayLinks>(provider => provider.GetRequiredService<Displays.ApiDisplayLinks>());
        services.AddSingleton<IValidateOptions<Core.Displays.DisplayOptions>, Displays.DisplayBaseUrlValidator>();
        services.AddSingleton<PrinterControlConfirmations>();
        services.AddSingleton<MailOAuthFlows>();
        services.AddSingleton(new LiveTopic(PrinterLiveEvents.Topic, ApiScopes.Admin));
        services.AddHostedService<PrinterLiveEvents>();

        services.AddSingleton<IChatClientFactory, ProviderChatClientFactory>();
        services.AddSingleton<IEmbeddingGeneratorFactory, ProviderEmbeddingGeneratorFactory>();
        services.AddDataProtection().SetApplicationName("Marshal");
        services.AddOptions<KeyManagementOptions>().Configure<IOptions<PathsOptions>, ILoggerFactory>((options, paths, loggers) =>
            options.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(Path.Combine(paths.Value.Data, "keys")), loggers));

        services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            // Numbers are JSON numbers only, so OpenAPI (and the generated SPA types) describe them as `number`.
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });
        services.AddProblemDetails(options => options.CustomizeProblemDetails = UnexpectedProblems.Customize);
        services.AddApiVersioning(options =>
            {
                options.DefaultApiVersion = ApiVersions.V1;
                options.ReportApiVersions = true;
                options.ApiVersionReader = new UrlSegmentApiVersionReader();
            })
            .AddApiExplorer(options =>
            {
                options.GroupNameFormat = "'v'VVV";
                options.SubstituteApiVersionInUrl = true;
            })
            // A fixed title: the default is the host assembly name, which differs between the app and test hosts.
            .AddOpenApi(options => options.Document
                .AddDocumentTransformer((document, context, _) =>
                {
                    document.Info.Title = $"Marshal API | {context.DocumentName}";
                    return Task.CompletedTask;
                })
                .AddOperationTransformer<OpenApiRouteSummaries>()
                .AddDocumentTransformer<OpenApiSecurity>()
                .AddOperationTransformer<OpenApiSecurity>()
                .AddSchemaTransformer((schema, context, _) =>
                {
                    // Typed ids serialize as their Guid (GuidIdJsonConverter); the generator cannot see through the converter.
                    if (IsGuidId(context.JsonTypeInfo.Type))
                    {
                        schema.Type = JsonSchemaType.String;
                        schema.Format = "uuid";
                    }
                    else if ((Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type) == typeof(ChunkId))
                    {
                        // Chunk ids are 26-character base32 hashes (ChunkIdJsonConverter).
                        schema.Type = JsonSchemaType.String;
                        schema.MinLength = ChunkId.Length;
                        schema.MaxLength = ChunkId.Length;
                    }

                    return Task.CompletedTask;
                }));

        services.AddMarshalAuth(configuration);
        services.AddAuthorization(options =>
        {
            options.AddScopePolicies();
            options.AddMcpPolicy();
        });
        services.AddMarshalMcpServer();
        services.AddSingleton<Marshal.Api.Widgets.WidgetRuns>();

        services.AddMarshalHealthChecks();
        services.AddHostedService<MarshalStartup>();

        OpenTelemetryBuilder telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddAttributes([new("marshal.genai_semconv_version", GenAiConventions.Version)]))
            .WithTracing(tracing => tracing.AddSource(RunTracing.SourceName, ModelTelemetry.SourceName, McpToolSource.TracingSourceName))
            .WithMetrics(metrics => metrics.AddMeter(OpenTelemetryRunObserver.MeterName, ModelTelemetry.SourceName));
        // An endpoint that is no absolute URL is reported by TelemetryOptionsValidator at startup, so it only skips the exporter here.
        if (Uri.TryCreate(configuration["telemetry:otlpEndpoint"], UriKind.Absolute, out Uri? otlpEndpoint))
            telemetry.UseOtlpExporter(OpenTelemetry.Exporter.OtlpExportProtocol.Grpc, otlpEndpoint);

        return services;
    }

    private static bool IsGuidId(Type type) =>
        (Nullable.GetUnderlyingType(type) ?? type).GetInterfaces().Any(candidate => candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IGuidId<>));
}
