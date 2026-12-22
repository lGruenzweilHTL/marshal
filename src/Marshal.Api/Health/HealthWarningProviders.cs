using Marshal.Abstractions;
using Marshal.Abstractions.Health;
using Marshal.Abstractions.Mcp;
using Marshal.Abstractions.Skills;
using Marshal.Abstractions.Templates;
using Marshal.Api.Auth;
using Marshal.Api.Hosting;
using Marshal.Core.Configuration;
using Marshal.Core.Guard;
using Marshal.Core.Mcp;
using Marshal.Core.Satellites;
using Marshal.Core.Secrets;
using Marshal.Core.Tools;
using Marshal.Data;
using Marshal.Data.Persistence;
using Marshal.Integrations.HomeAssistant;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Health;

// The same conditions as the /health checks, as coded warnings with Marshal-authored messages. Error texts of
// external systems stay in the logs, /health and the config view: warnings reach the model as trusted output.

/// <summary><c>database.unreachable</c>.</summary>
internal sealed class DatabaseWarnings(IDbContextFactory<MarshalDbContext> contexts) : IHealthWarningProvider
{
    public async ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken)
    {
        await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Database.CanConnectAsync(cancellationToken)
            ? []
            : [new HealthCondition("database", "database.unreachable", HealthSeverity.Error,
                new HealthText("Die Datenbank ist nicht erreichbar.", "The database is unreachable."), "/system")];
    }
}

/// <summary><c>memory.vector_search_unavailable</c>.</summary>
internal sealed class MemoryWarnings(IDbContextFactory<MarshalDbContext> contexts) : IHealthWarningProvider
{
    public async ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken)
    {
        await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
        Result<string> version = await SqliteVectorExtension.ProbeAsync(db, cancellationToken);
        return version.IsSuccess
            ? []
            : [new HealthCondition("memory", "memory.vector_search_unavailable", HealthSeverity.Error,
                new HealthText("Die Vektorsuche des Gedächtnisses ist nicht verfügbar.", "Memory vector search is unavailable."), "/system")];
    }
}

/// <summary><c>config.reload_failed</c>, <c>config.skill_rejected</c>, <c>config.template_rejected</c>.</summary>
internal sealed class ConfigurationWarnings(YamlConfigFile<RiskRulesFile> risk, YamlConfigFile<SatellitesFile> satellites, YamlConfigFile<PluginsFile> plugins, ISkillCatalog skills, ITemplateCatalog templates) : IHealthWarningProvider
{
    private const string Link = "/system/config";

    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>(
        [
            .. new[] { (risk.FileName, risk.LastError), (satellites.FileName, satellites.LastError), (plugins.FileName, plugins.LastError) }
                .Where(file => file.LastError is not null)
                .Select(file => new HealthCondition($"config:{file.FileName}", "config.reload_failed", HealthSeverity.Warning,
                    new HealthText($"{file.FileName} konnte nicht neu geladen werden; die vorherige Version ist aktiv.", $"{file.FileName} failed to reload; the previous version is active."), Link)),
            .. skills.Errors.Select(error => new HealthCondition($"config:{error.File}", "config.skill_rejected", HealthSeverity.Warning,
                new HealthText($"Der Skill {error.File} wurde abgelehnt.", $"The skill {error.File} was rejected."), Link)),
            .. templates.Errors.Select(error => new HealthCondition($"config:templates/{error.File}", "config.template_rejected", HealthSeverity.Warning,
                new HealthText($"Die Vorlage templates/{error.File} wurde abgelehnt.", $"The template templates/{error.File} was rejected."), Link)),
        ]);
}

/// <summary><c>secrets.missing</c>, naming the reference, never a value.</summary>
internal sealed class SecretWarnings(SecretHealth secrets) : IHealthWarningProvider
{
    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>(
        [
            .. secrets.MissingOptional.Select(reference => new HealthCondition($"secrets:{reference}", "secrets.missing", HealthSeverity.Warning,
                new HealthText($"Die Secret-Referenz {reference} lässt sich nicht auflösen.", $"The secret reference {reference} does not resolve."), "/security/secrets")),
        ]);
}

/// <summary><c>tools.unknown_core_namespace</c>.</summary>
internal sealed class ToolsWarnings(IOptions<ToolsOptions> options, IMcpServerCatalog catalog, IPluginCatalog plugins) : IHealthWarningProvider
{
    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken)
    {
        HashSet<string> known = [.. ReservedNamespaces.All, .. catalog.Servers.Select(server => server.Namespace), .. plugins.Plugins.Select(plugin => plugin.Id)];
        return ValueTask.FromResult<IReadOnlyList<HealthCondition>>(
        [
            .. options.Value.CoreNamespaces.Where(name => !known.Contains(name)).Select(name => new HealthCondition($"tools:{name}", "tools.unknown_core_namespace", HealthSeverity.Warning,
                new HealthText($"tools.core nennt den unbekannten Namensraum '{name}'.", $"tools.core names the unknown namespace '{name}'."), "/system/config")),
        ]);
    }
}

/// <summary><c>homeassistant.disconnected</c>.</summary>
internal sealed class HomeAssistantWarnings(IHomeAssistantCache cache, IOptions<HomeAssistantOptions> options) : IHealthWarningProvider
{
    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>(options.Value.Url is null || cache.Current is not null
            ? []
            : [new HealthCondition("homeassistant", "homeassistant.disconnected", HealthSeverity.Warning,
                new HealthText("Home Assistant ist nicht verbunden; Hausteuerung und Timer warten darauf.", "Home Assistant is not connected; home control and timers wait for it."), "/system")]);
}

/// <summary><c>mcp.unreachable</c>, <c>mcp.untrusted_tools_unmatched</c>, <c>mcp.config_rejected</c>.</summary>
internal sealed class McpWarnings(McpToolSources sources, IMcpServerCatalog catalog) : IHealthWarningProvider
{
    private const string Link = "/system/config";

    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>(
        [
            .. sources.Statuses.Where(status => status.State == McpServerState.Down).Select(status => new HealthCondition($"mcp:{status.ServerId}", "mcp.unreachable", HealthSeverity.Warning,
                new HealthText($"Der MCP-Server {status.ServerId} ist nicht erreichbar.", $"The MCP server {status.ServerId} is unreachable."), Link)),
            .. sources.Statuses.Where(status => status.UnmatchedUntrustedTools.Count > 0).Select(status => new HealthCondition($"mcp:{status.ServerId}", "mcp.untrusted_tools_unmatched", HealthSeverity.Warning,
                new HealthText(
                    $"untrustedTools des MCP-Servers {status.ServerId} trifft kein Werkzeug: {string.Join(", ", status.UnmatchedUntrustedTools)}.",
                    $"untrustedTools of the MCP server {status.ServerId} matches no tool: {string.Join(", ", status.UnmatchedUntrustedTools)}."), Link)),
            .. catalog.Errors.Select(error => new HealthCondition($"mcp:{error.File}", "mcp.config_rejected", HealthSeverity.Warning,
                new HealthText($"Die MCP-Server-Datei mcp/{error.File} wurde abgelehnt.", $"The MCP server file mcp/{error.File} was rejected."), Link)),
        ]);
}

/// <summary><c>auth.no_login_provider</c>: nobody can sign in.</summary>
internal sealed class LoginProviderWarnings(IOptions<Marshal.Api.Auth.AuthOptions> options) : IHealthWarningProvider
{
    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>(options.Value.Providers.Count > 0
            ? []
            : [new HealthCondition("auth", "auth.no_login_provider", HealthSeverity.Warning,
                new HealthText("Es ist kein Login-Anbieter konfiguriert (auth.providers); niemand kann sich anmelden.", "No login provider is configured (auth.providers); nobody can sign in."), "/system/config")]);
}

/// <summary><c>models.tier_missing</c>: no model for the fast or standard tier. The advisor tier is optional.</summary>
internal sealed class ModelWarnings(IOptions<Marshal.Core.Models.ModelRoutingOptions> options) : IHealthWarningProvider
{
    private static readonly Marshal.Abstractions.Models.ModelTier[] _required = [Marshal.Abstractions.Models.ModelTier.Fast, Marshal.Abstractions.Models.ModelTier.Standard];

    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken) =>
        ValueTask.FromResult<IReadOnlyList<HealthCondition>>(
        [
            .. _required.Where(tier => !options.Value.Models.Values.Any(model => model is not null && model.Tier == tier)).Select(tier => new HealthCondition($"models:{tier}", "models.tier_missing", HealthSeverity.Warning,
                new HealthText($"Für die Stufe {tier} ist kein Modell konfiguriert.", $"No model is configured for the {tier} tier."), "/system/config")),
        ]);
}

/// <summary>
/// <c>model.unreachable</c>, <c>model.unauthorized</c>, <c>model.missing</c>: every configured model and the embedding
/// model is looked up at its provider with a listing request about every five minutes (never a completion, so it costs
/// nothing). The warning goes when a later lookup succeeds. The messages name the model, never text of the provider.
/// </summary>
internal sealed class ModelAvailabilityWarnings(IOptions<Marshal.Core.Models.ModelRoutingOptions> options, Marshal.Core.Models.IModelCatalogProbe probe, TimeProvider time) : IHealthWarningProvider, IDisposable
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _refreshing = new(1, 1);
    private DateTimeOffset _checkedAt = DateTimeOffset.MinValue;
    private IReadOnlyList<HealthCondition> _conditions = [];

    public void Dispose() => _refreshing.Dispose();

    public async ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken)
    {
        await _refreshing.WaitAsync(cancellationToken);
        try
        {
            if (time.GetUtcNow() - _checkedAt >= Interval)
            {
                _conditions = await CheckAsync(cancellationToken);
                _checkedAt = time.GetUtcNow();
            }

            return _conditions;
        }
        finally
        {
            _refreshing.Release();
        }
    }

    private async Task<IReadOnlyList<HealthCondition>> CheckAsync(CancellationToken cancellationToken)
    {
        Marshal.Core.Models.ModelRoutingOptions routing = options.Value;
        List<(string Component, Marshal.Core.Models.ModelEndpoint Target)> targets =
        [
            .. routing.Models.Where(model => model.Value is not null).Select(model => ($"model:{model.Key}", new Marshal.Core.Models.ModelEndpoint(model.Value.Provider, model.Value.Endpoint, model.Value.ApiKey, model.Value.Model))),
        ];
        if (routing.Embedding is { } embedding)
            targets.Add(("model:embedding", new Marshal.Core.Models.ModelEndpoint(embedding.Provider, embedding.Endpoint, embedding.ApiKey, embedding.Model)));

        Marshal.Core.Models.ModelAvailability[] results = await Task.WhenAll(targets.Select(item => ProbeAsync(item.Target, cancellationToken)));
        return [.. targets.Zip(results, (item, result) => Condition(item.Component, item.Target, result)).OfType<HealthCondition>()];
    }

    private async Task<Marshal.Core.Models.ModelAvailability> ProbeAsync(Marshal.Core.Models.ModelEndpoint target, CancellationToken cancellationToken)
    {
        try
        {
            return await probe.ProbeAsync(target, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Marshal.Core.Models.ModelAvailability.Unreachable;
        }
    }

    private static HealthCondition? Condition(string component, Marshal.Core.Models.ModelEndpoint target, Marshal.Core.Models.ModelAvailability result)
    {
        const string link = "/system/config";
        string name = target.Model;
        return result switch
        {
            Marshal.Core.Models.ModelAvailability.Unreachable => new HealthCondition(component, "model.unreachable", HealthSeverity.Warning,
                new HealthText($"Der Anbieter des Modells {name} ist nicht erreichbar.", $"The provider of the model {name} is unreachable."), link),
            Marshal.Core.Models.ModelAvailability.Unauthorized => new HealthCondition(component, "model.unauthorized", HealthSeverity.Warning,
                new HealthText($"Der Anbieter des Modells {name} lehnt den API-Schlüssel ab.", $"The provider of the model {name} refuses the API key."), link),
            Marshal.Core.Models.ModelAvailability.Missing when target.Provider == Marshal.Core.Models.ModelProviders.Ollama => new HealthCondition(component, "model.missing", HealthSeverity.Warning,
                new HealthText($"Das Modell {name} ist auf dem Server nicht vorhanden. Lade es mit: ollama pull {name}", $"The model {name} is not on the server. Download it with: ollama pull {name}"), link),
            Marshal.Core.Models.ModelAvailability.Missing => new HealthCondition(component, "model.missing", HealthSeverity.Warning,
                new HealthText($"Das Modell {name} ist beim Anbieter nicht vorhanden.", $"The model {name} is not available at the provider."), link),
            _ => null,
        };
    }
}

/// <summary>
/// <c>http.forwarded_headers_unconfigured</c>: forwarded headers are on, no proxy is trusted besides loopback and no passkey
/// domain is pinned, and a request actually carried <c>X-Forwarded-*</c> headers from an untrusted peer (so they were ignored).
/// </summary>
internal sealed class HttpWarnings(IOptions<HttpOptions> http, IOptions<AuthOptions> auth, IForwardedHeadersObserver observer) : IHealthWarningProvider
{
    public ValueTask<IReadOnlyList<HealthCondition>> GetConditionsAsync(CancellationToken cancellationToken)
    {
        bool domainSet = auth.Value.Providers.Any(provider => provider.Type == LoginProviderOptions.LocalType && !string.IsNullOrWhiteSpace(provider.ServerDomain));
        ForwardedHeadersSighting? sighting = observer.FirstSighting;
        return ValueTask.FromResult<IReadOnlyList<HealthCondition>>(sighting is not null && http.Value.TrustForwardedHeaders && http.Value.TrustedProxies.Count == 0 && !domainSet
            ?
            [new HealthCondition("http", "http.forwarded_headers_unconfigured", HealthSeverity.Warning,
                new HealthText(
                    $"Weitergeleitete Header von {sighting.Peer} wurden ignoriert, weil die Adresse nicht vertraut wird. Hinter einem Reverse Proxy auf dieser Adresse http.trustedProxies setzen.",
                    $"Forwarded headers from {sighting.Peer} were ignored because the address is not trusted. If that is your reverse proxy, set http.trustedProxies."), "/system/config")]
            : []);
    }
}
