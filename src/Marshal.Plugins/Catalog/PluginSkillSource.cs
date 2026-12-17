using Marshal.Abstractions.Configuration;
using Marshal.Abstractions.Skills;
using Marshal.Core.Skills;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// The skills of active plugins. A plugin with a broken skill is invalid as a whole, so there are no errors here.
/// </summary>
public sealed class PluginSkillSource(IPluginCatalog catalog) : ISkillSource
{
    public IReadOnlyList<SourcedSkill> Skills =>
    [
        .. catalog.Plugins
            .Where(plugin => plugin.State == PluginState.Active)
            .SelectMany(plugin => plugin.Checked.Skills.Select(skill => new SourcedSkill(skill, $"plugins/{plugin.Id}/skills/{skill.Name}/{FileSkillCatalog.SkillFile}"))),
    ];

    public IReadOnlyList<ConfigFileError> Errors => [];
}
