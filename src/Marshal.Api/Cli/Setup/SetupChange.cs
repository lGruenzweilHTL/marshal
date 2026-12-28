using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup;

/// <summary>What changing the settings of an install did.</summary>
/// <param name="Changed">The files written, with what changed in each.</param>
/// <param name="NotApplied">Answers that were not applied, with the reason and what to do; never empty text.</param>
/// <param name="Notes">Other things to tell the operator (owners that could not be set, a proposal file).</param>
/// <param name="Backup">The folder the old files were copied to, or null when nothing was written (or an upgrade, whose caller made the copy).</param>
/// <param name="ComposeEdited">True when <c>compose.yaml</c> was edited by the operator and was therefore left alone.</param>
internal sealed record SetupChangeResult(IReadOnlyList<string> Changed, IReadOnlyList<string> NotApplied, IReadOnlyList<string> Notes, string? Backup, bool ComposeEdited = false)
{
    public bool NothingChanged => Changed.Count == 0 && NotApplied.Count == 0;
}

/// <summary>
/// Changes the settings of an existing install (design D12). <c>marshal.yaml</c> is patched with the keys whose value is not
/// already what the answers say, so comments and other edits stay. <c>compose.yaml</c> is replaced only when the file on disk is
/// what the template of the version that wrote it renders for the old answers; an edited file is left alone and the new one goes
/// to <c>compose.yaml.new</c>. The old <c>compose.yaml</c> and <c>config/</c> are copied to <c>backups/&lt;stamp&gt;/</c> first, like
/// <c>update.sh</c> does. Nothing is written when nothing changed, and what was written is read back before it is reported.
/// </summary>
internal sealed class SetupChange(IYamlPatcher patcher, ISetupWriter writer, string root, string exampleDirectory, string templatesDirectory, Func<DateTime> now)
{
    private const UnixFileMode ReadableFile = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const string ConfigMain = "config/marshal.yaml";
    private const string HaMcp = "config/mcp/ha.yaml";

    /// <param name="existing">The install as it is.</param>
    /// <param name="updated">The answers to apply.</param>
    /// <param name="layoutVersion">With an upgrade, the version the new <c>compose.yaml</c> names in its header (this release), whatever its image line says.</param>
    /// <param name="upgrade">True to render <c>compose.yaml</c> with the template of this version; otherwise the file keeps the layout of the
    /// version that wrote it (a change of settings never upgrades). An upgrade is made by <c>update.sh</c>, which has copied
    /// <c>compose.yaml</c> and <c>config/</c> to <c>backups/</c> already, so it makes no second copy (a second folder would be the one
    /// <c>update.sh --rollback</c> picks), and it leaves <c>config/marshal.yaml</c> alone when <c>compose.yaml</c> was edited: the
    /// new layout is then only proposed, and settings that need it (the HTTPS port) must not be promised.</param>
    public Result<SetupChangeResult> Apply(ExistingInstall existing, SetupDraft updated, bool upgrade = false, string? layoutVersion = null)
    {
        SetupDraft old = existing.Draft;
        string tag = existing.ImageTag;
        var writes = new List<(SetupFile File, string What)>();
        var notApplied = new List<string>();
        var notes = new List<string>();

        // marshal.yaml: only the keys that differ from the file.
        string mainText = File.ReadAllText(Path.Combine(root, ConfigMain));
        ConfigDocument current = ConfigDocument.Parse(mainText) ?? ConfigDocument.Empty;
        (List<YamlPatchOperation> patch, List<string> changedKeys) = Differences(current, SetupRenderer.ConfigOperations(old), SetupRenderer.ConfigOperations(updated), old, updated, notApplied);
        bool composeEdited = !Same(existing.ComposeText, ComposeRenderer.ComposeOf(existing.WrittenBy, old));
        if (upgrade && composeEdited)
            patch.Clear();
        string patchedMain = mainText;
        if (patch.Count > 0)
        {
            Result<string> patched = patcher.Apply(mainText, patch);
            if (patched.IsFailure)
                return Result.Failure<SetupChangeResult>(patched.Error);
            patchedMain = patched.Value;
        }

        (SetupFileOwner owner, UnixFileMode mode) = SetupRenderer.ConfigOwnership(updated);
        if (patchedMain != mainText)
            writes.Add((new SetupFile(ConfigMain, patchedMain, owner, mode), $"{ConfigMain} ({string.Join(", ", changedKeys)})"));

        // Files of the services and of Home Assistant's MCP server.
        Result<bool> mcp = PlanServiceFiles(old, updated, owner, mode, writes);
        if (mcp.IsFailure)
            return Result.Failure<SetupChangeResult>(mcp.Error);

        string[] deletes = [.. RemovedFiles(old, updated)];

        PlanCompose(existing, updated, tag, upgrade, layoutVersion, writes, notApplied);
        PlanCaddyfile(old, updated, writes, notApplied, notes);

        foreach ((string name, string value) in updated.Secrets.OrderBy(secret => secret.Key, StringComparer.Ordinal))
        {
            string path = Path.Combine(root, "secrets", name);
            if (!File.Exists(path) || File.ReadAllText(path).TrimEnd('\r', '\n') != value)
                writes.Add((new SetupFile($"secrets/{name}", value, SetupFileOwner.Application, PrivateFile), $"secrets/{name}"));
        }

        foreach (string name in old.Secrets.Keys.Except(updated.Secrets.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            notes.Add($"secrets/{name} is no longer used; delete it when you like.");

        // The config editor needs the folder as it is now, not only the files that change: its group and write mode.
        bool share = updated.ConfigEditor && (!old.ConfigEditor || old.ConfigGroup != updated.ConfigGroup);
        if (writes.Count == 0 && deletes.Length == 0 && !share)
            return new SetupChangeResult([], notApplied, notes, null, composeEdited);

        // compose.yaml, the Caddyfile and config/ as they are now, and the secrets about to be replaced: before anything is changed.
        IEnumerable<string> toKeep = ["compose.yaml", ComposeRenderer.CaddyfilePath, .. InstallBackup.ConfigFiles(root), .. writes.Select(write => write.File.Path).Where(path => path.StartsWith("secrets/", StringComparison.Ordinal))];
        string? backup = null;
        if (!upgrade)
        {
            Result<string> kept = new InstallBackup(writer, root, now).Create(toKeep);
            if (kept.IsFailure)
                return Result.Failure<SetupChangeResult>(kept.Error);
            backup = kept.Value;
        }

        var changed = new List<string>();
        foreach ((SetupFile file, string what) in writes)
        {
            Result<IReadOnlyList<string>> written = writer.Write(file, overwrite: true);
            if (written.IsFailure)
            {
                notApplied.Add($"{file.Path} was not written: {written.Error.Message}");
                continue;
            }

            changed.Add(what);
            notes.AddRange(written.Value);
        }

        foreach (string path in deletes)
        {
            Result<bool> deleted = writer.Delete(path);
            if (deleted.IsFailure)
                notApplied.Add(deleted.Error.Message);
            else
                changed.Add($"{path} removed");
        }

        if (share)
        {
            Result<IReadOnlyList<string>> shared = writer.ShareTree("config");
            if (shared.IsFailure)
                notApplied.Add($"config/ could not be given to the config editor: {shared.Error.Message}");
            else if (shared.Value.Count > 0)
                notApplied.AddRange(shared.Value.Select(note => $"The config editor cannot save yet. {note}"));
            else
                changed.Add($"config/ (group {updated.ConfigGroup} with write access for the config editor)");
        }

        notApplied.AddRange(ReadBack(patch, writes));
        return new SetupChangeResult(changed, notApplied, notes, backup, composeEdited);
    }

    // The operations whose value changed between the old answers and the new ones, merged into the file, and the keys the answers no longer have.
    private (List<YamlPatchOperation> Patch, List<string> Keys) Differences(ConfigDocument current, List<YamlPatchOperation> before, List<YamlPatchOperation> after, SetupDraft old, SetupDraft updated, List<string> notApplied)
    {
        (List<YamlPatchOperation> patch, List<string> keys) = ConfigChangePlanner.Plan(current, before, after);

        // A service that was set up and is not ticked any more: its keys go.
        foreach (ISetupService service in SetupServices.Selected(old).Where(service => !service.Later && !SetupServices.Selected(updated).Contains(service)))
        {
            // Single sign-on is an entry of a list and an MCP server is a file: both are removed elsewhere. Files the operator may have
            // edited (the plugin quickstart) are never deleted.
            if (service.OwnedPaths.Count == 0 && service.Files(old, templatesDirectory).Any(file => !file.Path.StartsWith("mcp/", StringComparison.Ordinal)))
            {
                notApplied.Add($"{service.Name} is still set up: the installer cannot remove it. Remove it in the config editor or by hand.");
                continue;
            }

            foreach (string path in service.OwnedPaths.Where(current.Has).Where(path => !patch.OfType<YamlRemoveOperation>().Any(remove => remove.Path == path)))
            {
                patch.Add(new YamlRemoveOperation(path));
                keys.Add($"{path} removed");
            }
        }

        return (patch, keys);
    }

    private Result<bool> PlanServiceFiles(SetupDraft old, SetupDraft updated, SetupFileOwner owner, UnixFileMode mode, List<(SetupFile File, string What)> writes)
    {
        // What the old answers would write: only a key that differs between old and new answers is touched, so what the operator wrote
        // by hand (a token under a name of their own) stays.
        var before = SetupServices.Selected(old).Where(service => !service.Later).SelectMany(service => service.Files(old, templatesDirectory))
            .ToDictionary(file => file.Path, file => ConfigDocument.Parse(file.Content) ?? ConfigDocument.Empty, StringComparer.Ordinal);
        foreach (ServiceFile file in SetupServices.Selected(updated).Where(service => !service.Later).SelectMany(service => service.Files(updated, templatesDirectory)))
        {
            string relative = $"config/{file.Path}";
            string path = Path.Combine(root, relative);
            if (!File.Exists(path))
            {
                writes.Add((new SetupFile(relative, file.Content, owner, mode), relative));
                continue;
            }

            // An existing file of a service is changed key by key (url, description, token), never replaced.
            if (!file.Path.StartsWith("mcp/", StringComparison.Ordinal))
                continue;

            string text = File.ReadAllText(path);
            ConfigDocument existingFile = ConfigDocument.Parse(text) ?? ConfigDocument.Empty;
            ConfigDocument wanted = ConfigDocument.Parse(file.Content) ?? ConfigDocument.Empty;
            var operations = new List<YamlPatchOperation>();
            foreach (string key in new[] { "id", "url", "description", "authTokenSecret" })
            {
                if (wanted.Text(key) == existingFile.Text(key) || (before.TryGetValue(file.Path, out ConfigDocument? answered) && answered.Text(key) == wanted.Text(key)))
                    continue;
                operations.Add(wanted.Text(key).Length == 0 ? new YamlRemoveOperation(key) : existingFile.Has(key) ? new YamlSetOperation(key, wanted.Text(key)) : new YamlAddOperation("", key, wanted.Text(key)));
            }

            if (operations.Count == 0)
                continue;

            Result<string> patched = patcher.Apply(text, operations);
            if (patched.IsFailure)
                return Result.Failure<bool>(patched.Error);
            writes.Add((new SetupFile(relative, patched.Value, owner, mode), $"{relative} ({string.Join(", ", operations.Select(operation => operation.Path.Length > 0 ? operation.Path : ((YamlAddOperation)operation).Key))})"));
        }

        // Home Assistant's MCP server follows the address of Home Assistant, when that was changed in this run; an address the
        // operator set there stays otherwise, and a file the operator deleted stays deleted.
        if (updated.HaUrl.Length > 0 && updated.HaUrl != old.HaUrl)
        {
            string wanted = $"{updated.HaUrl.TrimEnd('/')}/api/mcp/assist";
            string path = Path.Combine(root, HaMcp);
            string example = Path.Combine(exampleDirectory, "mcp", "ha.yaml");
            if (!File.Exists(path) && File.Exists(example))
            {
                Result<string> created = patcher.Apply(File.ReadAllText(example), [new YamlSetOperation("url", wanted)]);
                if (created.IsFailure)
                    return Result.Failure<bool>(created.Error);
                writes.Add((new SetupFile(HaMcp, created.Value, owner, mode), HaMcp));
            }
            else if (File.Exists(path) && (ConfigDocument.Parse(File.ReadAllText(path)) ?? ConfigDocument.Empty).Text("url") != wanted)
            {
                Result<string> patched = patcher.Apply(File.ReadAllText(path), [new YamlSetOperation("url", wanted)]);
                if (patched.IsFailure)
                    return Result.Failure<bool>(patched.Error);
                writes.Add((new SetupFile(HaMcp, patched.Value, owner, mode), $"{HaMcp} (url)"));
            }
        }

        return true;
    }

    // The MCP servers the operator removed, and Home Assistant's when its address was removed. Their token leaves compose.yaml, so a
    // file left behind would name a secret that is not there. The files are in the backup.
    private IEnumerable<string> RemovedFiles(SetupDraft old, SetupDraft updated)
    {
        IEnumerable<string> McpFiles(SetupDraft draft) =>
            SetupServices.Selected(draft).Where(service => !service.Later).SelectMany(service => service.Files(draft, templatesDirectory)).Select(file => $"config/{file.Path}").Where(path => path.StartsWith("config/mcp/", StringComparison.Ordinal));

        IEnumerable<string> gone = McpFiles(old).Except(McpFiles(updated), StringComparer.Ordinal);
        if (old.HaUrl.Length > 0 && updated.HaUrl.Length == 0)
            gone = gone.Append(HaMcp);
        return gone.Where(path => File.Exists(Path.Combine(root, path)));
    }

    private void PlanCompose(ExistingInstall existing, SetupDraft updated, string tag, bool upgrade, string? layoutVersion, List<(SetupFile File, string What)> writes, List<string> notApplied)
    {
        string before = ComposeRenderer.ComposeOf(existing.WrittenBy, existing.Draft);
        string after = upgrade ? ComposeRenderer.Compose(updated, tag, layoutVersion) : WithHeader(ComposeRenderer.ComposeOf(existing.WrittenBy, updated, tag), existing.WrittenBy);
        if (!upgrade && Same(before, after) && !Same(ComposeRenderer.Compose(existing.Draft, tag), ComposeRenderer.Compose(updated, tag)))
        {
            // The layout of the old version has no place for what the answers changed.
            notApplied.Add($"compose.yaml was written by Marshal {existing.WrittenBy}, whose layout cannot hold this change. Run ./update.sh first: it brings compose.yaml to the layout of this version.");
            return;
        }

        if (Same(before, after) || Same(existing.ComposeText, after))
            return;

        if (Same(existing.ComposeText, before))
        {
            writes.Add((new SetupFile("compose.yaml", after, SetupFileOwner.Operator, ReadableFile), "compose.yaml"));
            return;
        }

        // The operator edited the file: it stays, and the new one is next to it.
        writes.Add((new SetupFile("compose.yaml.new", after, SetupFileOwner.Operator, ReadableFile), "compose.yaml.new (compose.yaml was edited and is unchanged)"));
        if (upgrade)
        {
            notApplied.Add($"compose.yaml was edited, so it keeps its content (only the image line changed) and the layout of this version is in compose.yaml.new. What the new layout changes:{Environment.NewLine}{Diff(before, after)}{Environment.NewLine}"
                + "Merge it (diff compose.yaml compose.yaml.new), or replace the file with compose.yaml.new, then run: docker compose up -d");
            return;
        }

        notApplied.Add($"compose.yaml was edited, so it is unchanged and these settings do not apply until you merge them from compose.yaml.new:{Environment.NewLine}{Diff(before, after)}{Environment.NewLine}"
            + "Merge them (diff compose.yaml compose.yaml.new), or replace the file with compose.yaml.new, then run: docker compose up -d");
    }

    // The header names the version whose layout the file has; a change of settings does not change the layout.
    private static string WithHeader(string compose, string writtenBy) =>
        System.Text.RegularExpressions.Regex.Replace(compose, @"^(# Written by `marshal init` for Marshal )\S+(\. )", $"${{1}}{writtenBy}$2", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private void PlanCaddyfile(SetupDraft old, SetupDraft updated, List<(SetupFile File, string What)> writes, List<string> notApplied, List<string> notes)
    {
        string before = old.CaddyDomain.Length > 0 ? ComposeRenderer.Caddyfile(old) : "";
        string after = updated.CaddyDomain.Length > 0 ? ComposeRenderer.Caddyfile(updated) : "";
        string path = Path.Combine(root, ComposeRenderer.CaddyfilePath);
        if (after.Length == 0)
        {
            // No domain any more: the file stays where it is and nothing uses it.
            if (old.CaddyDomain.Length > 0 && File.Exists(path))
                notes.Add($"{ComposeRenderer.CaddyfilePath} is no longer used (there is no Caddy any more); delete it when you like.");
            return;
        }

        if (Same(before, after) || (File.Exists(path) && Same(File.ReadAllText(path), after)))
            return;

        if (!File.Exists(path) || Same(File.ReadAllText(path), before))
        {
            writes.Add((new SetupFile(ComposeRenderer.CaddyfilePath, after, SetupFileOwner.Operator, ReadableFile), ComposeRenderer.CaddyfilePath));
            return;
        }

        writes.Add((new SetupFile($"{ComposeRenderer.CaddyfilePath}.new", after, SetupFileOwner.Operator, ReadableFile), $"{ComposeRenderer.CaddyfilePath}.new (the Caddyfile was edited and is unchanged)"));
        notApplied.Add($"{ComposeRenderer.CaddyfilePath} was edited, so it is unchanged; the new one is in {ComposeRenderer.CaddyfilePath}.new.");
    }

    // What the files say now against what the answers wanted: a difference is reported instead of success.
    private List<string> ReadBack(List<YamlPatchOperation> patch, List<(SetupFile File, string What)> writes)
    {
        var problems = new List<string>();
        if (writes.All(write => write.File.Path != ConfigMain))
            return problems;

        var written = ConfigDocument.Parse(File.ReadAllText(Path.Combine(root, ConfigMain)));
        if (written is null)
            return [$"{ConfigMain} is not valid YAML after the change."];

        foreach (YamlPatchOperation operation in patch)
        {
            switch (operation)
            {
                case YamlSetOperation set when !ConfigValues.Same(written.Plain(set.Path), set.Value):
                    problems.Add($"{set.Path} in {ConfigMain} does not hold the new value after the change.");
                    break;
                case YamlAddOperation add when !ConfigValues.Same(written.Plain($"{add.Path}.{add.Key}"), add.Value):
                    problems.Add($"{add.Path}.{add.Key} in {ConfigMain} does not hold the new value after the change.");
                    break;
                case YamlRemoveOperation remove when written.Has(remove.Path):
                    problems.Add($"{remove.Path} is still in {ConfigMain}.");
                    break;
            }
        }

        return problems;
    }

    // The image tag and the version in the header are not compared: an update changes it, a change of settings does not.
    private static bool Same(string left, string right) => Normalize(left) == Normalize(right);

    private static string Normalize(string text)
    {
        string unified = text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
        string image = System.Text.RegularExpressions.Regex.Replace(unified, @"marshal:\S+", "marshal:TAG", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        return System.Text.RegularExpressions.Regex.Replace(image, @"^(# Written by `marshal init` for Marshal )\S+(\. )", "$1TAG$2", System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Multiline, TimeSpan.FromSeconds(1));
    }

    private static string Diff(string before, string after) =>
        string.Join(Environment.NewLine, LineDiff.Compute(before, after).Where(line => line.Kind != LineDiffKind.Equal).Select(line => (line.Kind == LineDiffKind.Added ? "  + " : "  - ") + line.Text));
}
