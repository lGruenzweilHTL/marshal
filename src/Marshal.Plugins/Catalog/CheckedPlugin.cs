using Marshal.Abstractions.Skills;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Editing;
using Marshal.Core.Skills;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Scripting;

namespace Marshal.Plugins.Catalog;

/// <summary>
/// Everything that can be said about a plugin from its files alone. Runs none of its code.
/// </summary>
/// <param name="Manifest">The manifest; null when it has problems.</param>
/// <param name="Script">The parsed script; null when it has problems or the plugin has no tools.</param>
/// <param name="Skills">Valid skills, ordered by name.</param>
/// <param name="Problems">Every reason why the plugin cannot run.</param>
public sealed record CheckedPlugin(PluginManifest? Manifest, PluginScript? Script, IReadOnlyList<Skill> Skills, IReadOnlyList<PluginProblem> Problems)
{
    private const string SkillsPrefix = "skills/";

    /// <summary>Checks manifest, script and skills of <paramref name="bundle"/> and collects all problems.</summary>
    public static CheckedPlugin Of(PluginBundle bundle, IReadOnlySet<string> bundledIds, IPluginScriptHost scripts, IConfigSecretScanner scanner)
    {
        List<PluginProblem> problems = [.. bundle.Problems];
        PluginManifest? manifest = ReadManifest(bundle, bundledIds, problems);
        PluginScript? script = ReadScript(bundle, manifest, scripts, problems);
        List<Skill> skills = ReadSkills(bundle, scanner, problems);
        if (manifest is { Tools.Count: 0 } && !bundle.Files.Keys.Any(path => path.StartsWith(SkillsPrefix, StringComparison.Ordinal)))
            problems.Add(new PluginProblem(PluginManifest.FileName, null, null, null, "The plugin needs at least one tool or skill."));

        return new CheckedPlugin(manifest, script, skills, [.. problems.Distinct()]);
    }

    private static PluginManifest? ReadManifest(PluginBundle bundle, IReadOnlySet<string> bundledIds, List<PluginProblem> problems)
    {
        if (!bundle.Files.TryGetValue(PluginManifest.FileName, out string? yaml))
        {
            if (!problems.Exists(problem => problem.File == PluginManifest.FileName))
                problems.Add(new PluginProblem(PluginManifest.FileName, null, null, null, "is missing."));
            return null;
        }

        PluginManifestResult result = PluginManifestParser.Parse(yaml, new PluginOrigin(bundle.Folder, bundle.IsBundled, bundledIds));
        problems.AddRange(result.Problems);
        return result.Manifest;
    }

    private static PluginScript? ReadScript(PluginBundle bundle, PluginManifest? manifest, IPluginScriptHost scripts, List<PluginProblem> problems)
    {
        string[] tools = [.. (manifest?.Tools ?? []).Select(tool => tool.Name)];
        if (bundle.Files.TryGetValue(PluginManifest.ScriptFileName, out string? source))
        {
            PluginScriptParse parsed = scripts.Parse(source, tools);
            problems.AddRange(parsed.Problems);
            return parsed.Script;
        }

        if (tools.Length > 0 && !problems.Exists(problem => problem.File == PluginManifest.ScriptFileName))
            problems.Add(new PluginProblem(PluginManifest.ScriptFileName, null, null, null, "is missing; the manifest declares tools."));
        return null;
    }

    private static List<Skill> ReadSkills(PluginBundle bundle, IConfigSecretScanner scanner, List<PluginProblem> problems)
    {
        var skills = new List<Skill>();
        IEnumerable<IGrouping<string, KeyValuePair<string, string>>> folders = bundle.Files
            .Where(file => file.Key.StartsWith(SkillsPrefix, StringComparison.Ordinal))
            .GroupBy(file => file.Key.Split('/')[1], StringComparer.Ordinal)
            .OrderBy(folder => folder.Key, StringComparer.Ordinal);
        foreach (IGrouping<string, KeyValuePair<string, string>> folder in folders)
        {
            string prefix = $"{SkillsPrefix}{folder.Key}/";
            string file = prefix + FileSkillCatalog.SkillFile;
            if (!bundle.Files.TryGetValue(file, out string? text))
            {
                problems.Add(new PluginProblem(file, null, null, null, "is missing."));
                continue;
            }

            var others = folder.Where(entry => entry.Key != file).ToDictionary(entry => entry.Key[prefix.Length..], entry => entry.Value, StringComparer.Ordinal);
            ConfigTextValidation<Skill> checkedSkill = FileSkillCatalog.ValidateText(folder.Key, text, scanner, others);
            if (checkedSkill.IsValid)
                skills.Add(checkedSkill.Value!);
            problems.AddRange(checkedSkill.Errors.Select(error => new PluginProblem(file, error.Path, error.Line, error.Column, error.Message)));
        }

        return skills;
    }
}
