using Marshal.Abstractions;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Plugins;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Settings;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// All plugins with their state. Reading never waits; changes of files, settings and decisions appear as a whole.
/// </summary>
public interface IPluginCatalog
{
    /// <summary>Every plugin, bundled ones first, then by id.</summary>
    IReadOnlyList<PluginEntry> Plugins { get; }

    /// <summary>User values that belong to no plugin.</summary>
    IReadOnlyList<PluginProblem> SettingsProblems { get; }

    /// <summary>A plugin by id; null when there is none.</summary>
    PluginEntry? Find(string pluginId);

    /// <summary>
    /// Approves or rejects the version an admin reviewed; rejecting the active version withdraws its approval.
    /// </summary>
    /// <returns>
    /// The plugin afterwards, or <c>plugin.not_found</c>, <c>plugin.bundled</c>, <c>plugin.invalid</c> or
    /// <c>plugin.changed</c> when the files differ from <paramref name="fingerprint"/>.
    /// </returns>
    Task<Result<PluginEntry>> DecideAsync(string pluginId, string fingerprint, bool approve, OwnerId actor, CancellationToken cancellationToken);
}

/// <summary>What a plugin does right now.</summary>
public enum PluginState
{
    /// <summary>Its tools and skills are offered.</summary>
    Active,

    /// <summary>Waits for an admin.</summary>
    Pending,

    /// <summary>An admin rejected it or withdrew its approval.</summary>
    Rejected,

    /// <summary>Its files have problems.</summary>
    Invalid,

    /// <summary>The user turned it off.</summary>
    Disabled,

    /// <summary>A required value of the user is missing or wrong.</summary>
    Incomplete,
}

/// <summary>One plugin at one moment. A running call keeps its entry and so the code that was approved.</summary>
/// <param name="Bundle">Its files.</param>
/// <param name="Checked">Manifest, script, skills and problems of the files.</param>
/// <param name="Approval">The decision; null for bundled and invalid plugins.</param>
/// <param name="Configuration">The manifest filled with the user's values; null without a valid manifest.</param>
/// <param name="State">What it does.</param>
public sealed record PluginEntry(PluginBundle Bundle, CheckedPlugin Checked, PluginApproval? Approval, PluginConfiguration? Configuration, PluginState State)
{
    /// <summary>Plugin id, equal to the folder name.</summary>
    public string Id => Bundle.Folder;

    /// <summary>Name of the plugin as a tool source.</summary>
    public string SourceName => PluginTool.SourceName(Id);

    /// <summary>Problems of the files and of the user's values.</summary>
    public IReadOnlyList<PluginProblem> Problems => [.. Checked.Problems, .. Configuration?.Problems ?? []];
}
