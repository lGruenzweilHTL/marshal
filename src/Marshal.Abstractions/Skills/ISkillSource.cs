using Marshal.Abstractions.Configuration;

namespace Marshal.Abstractions.Skills;

/// <summary>
/// One place skills come from: the files in <c>/config/skills/</c> or the active plugins.
/// </summary>
public interface ISkillSource
{
    /// <summary>Valid skills right now.</summary>
    IReadOnlyList<SourcedSkill> Skills { get; }

    /// <summary>Rejected skills; file and message start with the path relative to <c>/config</c>.</summary>
    IReadOnlyList<ConfigFileError> Errors { get; }
}

/// <summary>A skill and where it is from.</summary>
/// <param name="Skill">The skill.</param>
/// <param name="File">Its <c>SKILL.md</c>, relative to <c>/config</c>.</param>
public sealed record SourcedSkill(Skill Skill, string File);
