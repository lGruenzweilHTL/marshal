using System.Text.Json;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.LiveEvents;
using Marshal.Abstractions.Tokens;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Marshal.Api.Health;

/// <summary>
/// <c>/health</c>: liveness and readiness (database, configuration, secrets, MCP servers, memory vector search, core tool namespaces), unauthenticated, the overall status only.
/// </summary>
internal static class HealthEndpoints
{
    public static IHealthChecksBuilder AddMarshalHealthChecks(this IServiceCollection services)
    {
        services.AddSingleton<ISystemHealth, AggregatedSystemHealth>();
        services.AddSingleton(new LiveTopic(AggregatedSystemHealth.Topic, ApiScopes.StatsTasks));
        services.AddHostedService<SystemHealthMonitor>();
        services.AddSingleton<IHealthWarningProvider, DatabaseWarnings>();
        services.AddSingleton<IHealthWarningProvider, ConfigurationWarnings>();
        services.AddSingleton<IHealthWarningProvider, SecretWarnings>();
        services.AddSingleton<IHealthWarningProvider, McpWarnings>();
        services.AddSingleton<IHealthWarningProvider, MemoryWarnings>();
        services.AddSingleton<IHealthWarningProvider, ToolsWarnings>();
        services.AddSingleton<IHealthWarningProvider, HomeAssistantWarnings>();
        services.AddSingleton<IHealthWarningProvider, HttpWarnings>();
        return services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database")
            .AddCheck<ConfigurationHealthCheck>("config")
            .AddCheck<SecretsHealthCheck>("secrets")
            .AddCheck<McpHealthCheck>("mcp")
            .AddCheck<MemoryHealthCheck>("memory")
            .AddCheck<ToolsHealthCheck>("tools")
            .AddCheck<HomeAssistantHealthCheck>("homeassistant");
    }

    public static IEndpointRouteBuilder MapMarshalHealth(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResultStatusCodes =
            {
                [HealthStatus.Healthy] = StatusCodes.Status200OK,
                [HealthStatus.Degraded] = StatusCodes.Status200OK,
                [HealthStatus.Unhealthy] = StatusCodes.Status503ServiceUnavailable,
            },
            ResponseWriter = WriteAsync,
        }).AllowAnonymous();
        return app;
    }

    // Anonymous: the overall status only. Descriptions and warnings name configuration, hosts and files, so they
    // stay behind the signed-in /api/v1/system/health.
    private static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        return context.Response.WriteAsync(JsonSerializer.Serialize(new { status = report.Status.ToString().ToLowerInvariant() }, JsonSerializerOptions.Web), context.RequestAborted);
    }
}
