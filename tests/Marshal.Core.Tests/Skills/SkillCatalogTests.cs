using Marshal.Abstractions.Configuration;
using Marshal.Abstractions.Skills;
using Marshal.Core.Skills;

namespace Marshal.Core.Tests.Skills;

public sealed class SkillCatalogTests
{
    [Fact]
    public void SkillsOfAllSources_OrderedByName_FollowChanges()
    {
        var files = new Source(("b", "skills/b/SKILL.md"));
        var plugins = new Source(("a", "plugins/p/skills/a/SKILL.md"));
        var catalog = new SkillCatalog([files, plugins]);

        Assert.Equal(["a", "b"], catalog.Skills.Select(skill => skill.Name));
        Assert.Equal("plugins/p/skills/a/SKILL.md", catalog.Find("a")!.Body);

        plugins.Skills.Clear();

        Assert.Equal(["b"], catalog.Skills.Select(skill => skill.Name));
        Assert.Null(catalog.Find("a"));
    }

    [Fact]
    public void SameName_FirstSourceWins_OtherIsAnError()
    {
        var files = new Source(("advice", "skills/advice/SKILL.md")) { Errors = { new ConfigFileError("skills/bad/SKILL.md", "skills/bad/SKILL.md: broken") } };
        var catalog = new SkillCatalog([files, new Source(("advice", "plugins/p/skills/advice/SKILL.md"))]);

        Assert.Equal("skills/advice/SKILL.md", Assert.Single(catalog.Skills).Body);
        Assert.Equal(["skills/bad/SKILL.md", "plugins/p/skills/advice/SKILL.md"], catalog.Errors.Select(error => error.File));
        Assert.Contains("skills/advice/SKILL.md", catalog.Errors[1].Message, StringComparison.Ordinal);
    }

    private sealed class Source(params (string Name, string File)[] skills) : ISkillSource
    {
        public List<SourcedSkill> Skills { get; } = [.. skills.Select(skill => new SourcedSkill(new Skill(skill.Name, "d", skill.File, new Dictionary<string, string>()), skill.File))];

        public List<ConfigFileError> Errors { get; } = [];

        IReadOnlyList<SourcedSkill> ISkillSource.Skills => Skills;

        IReadOnlyList<ConfigFileError> ISkillSource.Errors => Errors;
    }
}
