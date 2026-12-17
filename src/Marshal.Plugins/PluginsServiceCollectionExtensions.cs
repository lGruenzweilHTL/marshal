using Marshal.Abstractions.Health;
using Marshal.Abstractions.Secrets;
using Marshal.Abstractions.Skills;
using Marshal.Abstractions.Tools;
using Marshal.Core;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Plugins.Bundled;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Http;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Marshal.Plugins;

/// <summary>
/// Registers plugins: their files, settings, approval state, sandbox, tools and skills. Call it after
/// <c>AddMarshalCore</c>, so MCP servers keep a namespace both want and the user's own skills win. The host starts
/// <see cref="PluginCatalog"/> once the database is migrated.
/// </summary>
public static class PluginsServiceCollectionExtensions
{
    public static IServiceCollection AddMarshalPlugins(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddMarshalConfigFile<PluginsFile>(PluginsFile.FileName, file => PluginsFile.Validate(file, BundledPlugins.ConfiguredIn));
        services.AddSingleton<IConfigFileKind, PluginsFileKind>();
        services.AddSingleton<YamlPluginSettings>();
        services.AddSingleton<IPluginSettingsSource>(provider => provider.GetRequiredService<YamlPluginSettings>());
        services.AddSingleton<ISecretReferenceSource, PluginSecretReferences>();

        services.AddSingleton<IPluginSource, EmbeddedPluginSource>();
        services.AddProxmoxSettings(configuration);
        services.AddSingleton<IPluginSource>(provider => new DirectoryPluginSource(
            Path.Combine(provider.GetRequiredService<IOptions<PathsOptions>>().Value.Config, DirectoryPluginSource.DirectoryName),
            provider.GetRequiredService<IConfigSecretScanner>(),
            provider.GetRequiredService<IConfigWatcher>(),
            provider.GetRequiredService<TimeProvider>()));

        services.AddSingleton(PluginLimits.Default);
        services.AddSingleton<IPluginScriptHost, JintScriptHost>();
        services.AddSingleton<PluginHttpConnector>();
        services.AddSingleton<PluginAnnouncer>();
        services.AddSingleton<PluginCatalog>();
        services.AddSingleton<IPluginCatalog>(provider => provider.GetRequiredService<PluginCatalog>());
        services.AddSingleton<IHealthWarningProvider>(provider => new PluginWarnings(provider.GetRequiredService<IPluginCatalog>(), provider.GetRequiredService<IToolRegistry>));
        services.AddSingleton<IToolSourceProvider, PluginToolSources>();
        services.AddSingleton<ISkillSource, PluginSkillSource>();
        return services;
    }

    /// <summary>The <c>proxmox</c> section of <c>marshal.yaml</c>, checked at startup, as settings of the bundled plugin.</summary>
    internal static IServiceCollection AddProxmoxSettings(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ProxmoxOptions>().Bind(configuration.GetSection("proxmox"))
            .Validate(options => options.Url is null || options.Url is { IsAbsoluteUri: true, Scheme: "https" }, "proxmox.url must be an absolute https URL.")
            .Validate(options => options.Url is null || ProxmoxOptions.IsTokenId(options.TokenId), "proxmox.tokenId must look like user@realm!name.")
            .Validate(options => options.Url is null || SecretName.IsValid(options.TokenSecret), "proxmox.tokenSecret must name a secret.")
            .Validate(options => options.CertificateFingerprint is null || CertificateFingerprint.Normalize(options.CertificateFingerprint) is not null, "proxmox.certificateFingerprint must be a SHA-256 fingerprint (64 hex digits, colons allowed).")
            .ValidateOnStart();
        services.AddSingleton<IPluginSettingsSource, ProxmoxPluginSettings>();
        return services;
    }
}
