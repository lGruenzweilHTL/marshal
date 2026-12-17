using Marshal.Abstractions.Configuration;
using Marshal.Abstractions.Skills;

namespace Marshal.Core.Skills;

/// <summary>
/// The skills of all sources in registration order. The first source with a name wins; the others' skill of that name
/// is an error.
/// </summary>
public sealed class SkillCatalog(IEnumerable<ISkillSource> sources) : ISkillCatalog
{
    private readonly ISkillSource[] _sources = [.. sources];

    public IReadOnlyList<Skill> Skills => [.. ByName().Select(group => group.First().Skill).OrderBy(skill => skill.Name, StringComparer.Ordinal)];

    public IReadOnlyList<ConfigFileError> Errors =>
    [
        .. _sources.SelectMany(source => source.Errors),
        .. ByName().SelectMany(group => group.Skip(1).Select(skipped =>
            new ConfigFileError(skipped.File, $"{skipped.File}: skill '{group.Key}' is skipped because {group.First().File} has the same name."))),
    ];

    public Skill? Find(string name) =>
        _sources.SelectMany(source => source.Skills).FirstOrDefault(sourced => sourced.Skill.Name == name)?.Skill;

    private IEnumerable<IGrouping<string, SourcedSkill>> ByName() =>
        _sources.SelectMany(source => source.Skills).GroupBy(sourced => sourced.Skill.Name, StringComparer.Ordinal);
}
