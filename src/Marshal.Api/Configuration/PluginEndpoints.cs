using System.Security.Claims;
using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Audit;
using Marshal.Abstractions.Plugins;
using Marshal.Abstractions.Tools;
using Marshal.Api.Auth;
using Marshal.Api.Problems;
using Marshal.Core.Configuration;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Catalog;
using Marshal.Plugins.Scripting;
using Marshal.Plugins.Settings;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Marshal.Api.Configuration;

/// <summary>
/// <c>/config/plugins</c>: every plugin with what it may do, its files for a review, and the decision. Only a signed-in
/// admin decides, never a token. A decision works on a read-only <c>/config</c>, because it is kept in the database.
/// </summary>
internal static class PluginEndpoints
{
    public static RouteGroupBuilder MapPluginEndpoints(this RouteGroupBuilder group)
    {
        RouteGroupBuilder plugins = group.MapGroup("/config/plugins").WithTags("Config");
        plugins.MapGet("", List).RequireAuthorization(Policies.Admin).WithName("ListPlugins")
            .WithDescription("Every plugin with its state, permissions, missing settings and errors.");
        plugins.MapGet("/{id}", Read).RequireAuthorization(Policies.Admin).WithName("GetPlugin")
            .WithDescription("A plugin with its current files and the files and permissions of the last approved version.");
        plugins.MapPost("/{id}/decision", DecideAsync).RequireAuthorization(Policies.Human, Policies.Admin).WithName("DecidePlugin")
            .WithDescription("Approves or rejects the version with the given fingerprint; rejecting an approved version withdraws the approval. 409 plugin.changed when the files changed after the review.");
        return group;
    }

    private static Ok<PluginList> List(IPluginCatalog catalog, IToolRegistry registry) =>
        TypedResults.Ok(new PluginList([.. catalog.Plugins.Select(plugin => PluginInfo.From(plugin, registry))], [.. catalog.SettingsProblems.Select(PluginIssue.From)]));

    private static Results<Ok<PluginDetail>, ProblemHttpResult> Read(string id, IPluginCatalog catalog, IToolRegistry registry, IPluginScriptHost scripts, IConfigSecretScanner scanner)
    {
        if (catalog.Find(id) is not { } plugin)
            return new Error("plugin.not_found", $"There is no plugin {id}.", ErrorType.NotFound).ToProblem();

        return TypedResults.Ok(new PluginDetail(
            PluginInfo.From(plugin, registry),
            plugin.Bundle.Fingerprint,
            Sorted(plugin.Bundle.Files),
            plugin.Approval?.ApprovedFiles is { } approved ? Sorted(approved) : null,
            ApprovedPermissions(plugin, scripts, scanner),
            plugin.Approval?.FirstSeen,
            plugin.Approval?.DecidedAt));
    }

    private static async Task<Results<Ok<PluginInfo>, ProblemHttpResult>> DecideAsync(
        string id, PluginDecisionRequest request, IPluginCatalog catalog, IToolRegistry registry, ClaimsPrincipal user, IAuditLog audit, CancellationToken ct)
    {
        Result<PluginEntry> decided = await catalog.DecideAsync(id, request.Fingerprint, request.Approve, user.Owner(), ct);
        if (decided.IsFailure)
            return decided.Error.ToProblem();

        (AuditActorKind kind, string actor) = user.Actor();
        await audit.RecordAsync(new AuditEntry(kind, actor, request.Approve ? "plugin.approve" : "plugin.reject", id, new { fingerprint = request.Fingerprint }), ct);
        return TypedResults.Ok(PluginInfo.From(decided.Value, registry));
    }

    private static SortedDictionary<string, string> Sorted(IReadOnlyDictionary<string, string> files) =>
        new(files.ToDictionary(file => file.Key, file => file.Value, StringComparer.Ordinal), StringComparer.Ordinal);

    // With the user's current values, so only differences of the plugin itself show up.
    private static PluginPermissions? ApprovedPermissions(PluginEntry plugin, IPluginScriptHost scripts, IConfigSecretScanner scanner)
    {
        if (plugin.Approval?.ApprovedFiles is not { } files)
            return null;

        var approved = CheckedPlugin.Of(new PluginBundle(plugin.Id, false, null, files, []), new HashSet<string>(), scripts, scanner);
        return approved.Manifest is null ? null : PluginPermissions.From(approved, plugin.Configuration);
    }
}

/// <summary>The plugins of the instance.</summary>
/// <param name="Plugins">Bundled plugins first, then by id.</param>
/// <param name="Problems">Entries of <c>plugins.yaml</c> that belong to no plugin.</param>
public sealed record PluginList(IReadOnlyList<PluginInfo> Plugins, IReadOnlyList<PluginIssue> Problems);

/// <summary>A plugin. All texts come from the plugin: show them, never render them as HTML.</summary>
/// <param name="Id">Plugin id.</param>
/// <param name="Name">Display name; null when the manifest is invalid.</param>
/// <param name="Version">The author's version text; null when the manifest is invalid.</param>
/// <param name="Description">One line; null when the manifest is invalid.</param>
/// <param name="Bundled">True for a plugin that is part of Marshal and needs no approval.</param>
/// <param name="State">What it does right now; only an active plugin has tools and skills.</param>
/// <param name="Approval">The decision about the current files; null for bundled and invalid plugins.</param>
/// <param name="Missing">Keys the user still has to set, relative to the plugin's section.</param>
/// <param name="Problems">Errors in the plugin's files and in the user's values.</param>
/// <param name="Permissions">What the plugin may do; null when the manifest is invalid.</param>
public sealed record PluginInfo(
    string Id,
    string? Name,
    string? Version,
    string? Description,
    bool Bundled,
    PluginState State,
    PluginApprovalState? Approval,
    IReadOnlyList<string> Missing,
    IReadOnlyList<PluginIssue> Problems,
    PluginPermissions? Permissions)
{
    internal static PluginInfo From(PluginEntry plugin, IToolRegistry registry) => new(
        plugin.Id,
        plugin.Checked.Manifest?.Name,
        plugin.Checked.Manifest?.Version,
        plugin.Checked.Manifest?.Description,
        plugin.Bundle.IsBundled,
        plugin.State,
        plugin.Approval?.State,
        plugin.Configuration?.Missing ?? [],
        [.. plugin.Problems.Select(PluginIssue.From), .. ToolProblems(plugin, registry)],
        plugin.Checked.Manifest is null ? null : PluginPermissions.From(plugin.Checked, plugin.Configuration));

    // An active plugin whose tools clash with another source, such as an MCP server with the same id, offers none.
    private static IEnumerable<PluginIssue> ToolProblems(PluginEntry plugin, IToolRegistry registry) =>
        plugin.State != PluginState.Active ? [] : registry.Current.Errors.Where(error => error.Source == plugin.SourceName)
            .Select(error => new PluginIssue(PluginManifest.FileName, "id", null, null, error.Message));
}

/// <summary>An error of a plugin or its settings, without secret values.</summary>
/// <param name="File">File, relative to the plugin's folder (or <c>plugins.yaml</c>).</param>
/// <param name="Path">Key path, or null.</param>
/// <param name="Line">1-based line, or null.</param>
/// <param name="Column">1-based column, or null.</param>
/// <param name="Message">What is wrong.</param>
public sealed record PluginIssue(string File, string? Path, int? Line, int? Column, string Message)
{
    internal static PluginIssue From(PluginProblem problem) => new(problem.File, problem.Path, problem.Line, problem.Column, problem.Message);
}

/// <summary>What a plugin may do.</summary>
/// <param name="Tools">Its tools.</param>
/// <param name="Connections">Servers it may talk to.</param>
/// <param name="Settings">Values the user can set.</param>
/// <param name="Skills">Its skills: instructions the agent follows.</param>
public sealed record PluginPermissions(
    IReadOnlyList<PluginToolInfo> Tools, IReadOnlyList<PluginConnectionInfo> Connections, IReadOnlyList<PluginSettingInfo> Settings, IReadOnlyList<PluginSkillInfo> Skills)
{
    internal static PluginPermissions From(CheckedPlugin plugin, PluginConfiguration? configuration)
    {
        PluginManifest manifest = plugin.Manifest!;
        return new PluginPermissions(
            [.. manifest.Tools.Select(tool => new PluginToolInfo($"{manifest.Namespace}.{tool.Name}", tool.Description, tool.Tier, tool.TrustedOutput, tool.Methods, tool.Persists, tool.Parameters))],
            [.. manifest.Connections.Select(connection => Connection(connection, configuration?.Connections.GetValueOrDefault(connection.Name)))],
            [.. manifest.Settings.Select(setting => new PluginSettingInfo(setting.Key, setting.Description, Value(configuration, setting), setting.IsRequired))],
            [.. plugin.Skills.Select(skill => new PluginSkillInfo(skill.Name, skill.Description))]);
    }

    private static PluginConnectionInfo Connection(PluginConnection declared, PluginConnectionConfiguration? effective) => new(
        declared.Name,
        (declared.Url ?? effective?.Url)?.ToString(),
        declared.Url is not null,
        declared.Auth.Type,
        declared.Auth.Type switch
        {
            PluginAuthType.Header => $"{declared.Auth.Name}: {declared.Auth.Format}",
            PluginAuthType.Query => $"{declared.Auth.Name}={declared.Auth.Format}",
            _ => null,
        },
        effective?.Secret?.Value,
        effective?.CertificateFingerprint is not null);

    private static string? Value(PluginConfiguration? configuration, PluginSetting setting)
    {
        JsonElement? value = configuration is not null && configuration.Settings.TryGetValue(setting.Key, out JsonElement set) ? set : setting.Default;
        return value?.ToString();
    }
}

/// <summary>A tool of a plugin.</summary>
/// <param name="Name">Full tool id, for example <c>sunshade.status</c>.</param>
/// <param name="Description">What the model reads about it.</param>
/// <param name="Tier">Tier when no rule in <c>risk.yaml</c> matches.</param>
/// <param name="TrustedOutput">True when its results do not count as third-party content.</param>
/// <param name="Methods">HTTP methods it may send.</param>
/// <param name="Persists">True when it changes something, so it needs confirmation after reading third-party content.</param>
/// <param name="Parameters">JSON Schema of its arguments.</param>
public sealed record PluginToolInfo(string Name, string Description, RiskTier Tier, bool TrustedOutput, IReadOnlyList<string> Methods, bool Persists, JsonElement Parameters);

/// <summary>A server a plugin may talk to.</summary>
/// <param name="Name">Name in the manifest.</param>
/// <param name="Url">Effective base URL; null when the user has not set it.</param>
/// <param name="FixedUrl">True when the plugin itself fixes the URL.</param>
/// <param name="Auth">Kind of authentication.</param>
/// <param name="AuthFormat">Header or query parameter with placeholders for the secret; null for other kinds.</param>
/// <param name="Secret">Name of the secret that is sent, never its value.</param>
/// <param name="PinnedCertificate">True when only one certificate is accepted.</param>
public sealed record PluginConnectionInfo(string Name, string? Url, bool FixedUrl, PluginAuthType Auth, string? AuthFormat, string? Secret, bool PinnedCertificate);

/// <summary>A setting of a plugin.</summary>
/// <param name="Key">Key in <c>plugins.yaml</c>.</param>
/// <param name="Description">What it does.</param>
/// <param name="Value">Effective value as text; null when it is not set.</param>
/// <param name="Required">True without a default.</param>
public sealed record PluginSettingInfo(string Key, string Description, string? Value, bool Required);

/// <summary>A skill of a plugin.</summary>
/// <param name="Name">Skill name.</param>
/// <param name="Description">When the agent uses it.</param>
public sealed record PluginSkillInfo(string Name, string Description);

/// <summary>A plugin with everything a review needs.</summary>
/// <param name="Plugin">State and permissions.</param>
/// <param name="Fingerprint">Version of the files; send it with the decision. Null when a file cannot be read.</param>
/// <param name="Files">Current files by path.</param>
/// <param name="ApprovedFiles">Files of the last approved version by path; null when none was approved.</param>
/// <param name="ApprovedPermissions">What the last approved version may do.</param>
/// <param name="FirstSeen">When the current files were first seen.</param>
/// <param name="DecidedAt">When the current files were decided on.</param>
public sealed record PluginDetail(
    PluginInfo Plugin,
    string? Fingerprint,
    IReadOnlyDictionary<string, string> Files,
    IReadOnlyDictionary<string, string>? ApprovedFiles,
    PluginPermissions? ApprovedPermissions,
    DateTimeOffset? FirstSeen,
    DateTimeOffset? DecidedAt);

/// <summary>A decision about a plugin.</summary>
/// <param name="Fingerprint">The version that was reviewed.</param>
/// <param name="Approve">False rejects it or withdraws its approval.</param>
public sealed record PluginDecisionRequest(string Fingerprint, bool Approve);
