using System.Globalization;
using Marshal.Abstractions;
using Marshal.Abstractions.Setup;
using Marshal.Api.Cli.Setup.Services;
using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup;

/// <summary>What changing the settings of an install did.</summary>
/// <param name="Changed">The files written, with what changed in each.</param>
/// <param name="NotApplied">Answers that were not applied, with the reason and what to do; never empty text.</param>
/// <param name="Notes">Other things to tell the operator (owners that could not be set, a proposal file).</param>
/// <param name="Backup">The folder the old files were copied to, or null when nothing was written.</param>
internal sealed record SetupChangeResult(IReadOnlyList<string> Changed, IReadOnlyList<string> NotApplied, IReadOnlyList<string> Notes, string? Backup)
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

    public Result<SetupChangeResult> Apply(ExistingInstall existing, SetupDraft updated)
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
        Result<bool> mcp = PlanServiceFiles(updated, owner, mode, writes);
        if (mcp.IsFailure)
            return Result.Failure<SetupChangeResult>(mcp.Error);

        PlanCompose(existing, updated, tag, writes, notApplied);
        PlanCaddyfile(old, updated, writes, notApplied);

        foreach ((string name, string value) in updated.Secrets.OrderBy(secret => secret.Key, StringComparer.Ordinal))
        {
            string path = Path.Combine(root, "secrets", name);
            if (!File.Exists(path) || File.ReadAllText(path).TrimEnd('\r', '\n') != value)
                writes.Add((new SetupFile($"secrets/{name}", value, SetupFileOwner.Application, PrivateFile), $"secrets/{name}"));
        }

        foreach (string name in old.Secrets.Keys.Except(updated.Secrets.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            notes.Add($"secrets/{name} is no longer used; delete it when you like.");

        if (writes.Count == 0)
            return new SetupChangeResult([], notApplied, notes, null);

        string backup = Backup(existing);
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

        notApplied.AddRange(ReadBack(patch, writes));
        return new SetupChangeResult(changed, notApplied, notes, backup);
    }

    // The operations whose value is not in the file yet, and the keys the answers no longer have.
    private (List<YamlPatchOperation> Patch, List<string> Keys) Differences(ConfigDocument current, List<YamlPatchOperation> before, List<YamlPatchOperation> after, SetupDraft old, SetupDraft updated, List<string> notApplied)
    {
        var patch = new List<YamlPatchOperation>();
        var keys = new List<string>();
        foreach (YamlPatchOperation operation in after)
        {
            switch (operation)
            {
                case YamlSetOperation set when !ConfigValues.Same(current.Plain(set.Path), set.Value):
                    patch.Add(set);
                    keys.Add(set.Path);
                    break;
                case YamlAddOperation add:
                    string path = $"{add.Path}.{add.Key}";
                    if (!ConfigValues.Same(current.Plain(path), add.Value))
                    {
                        patch.Add(current.Has(path) ? new YamlSetOperation(path, add.Value) : add);
                        keys.Add(path);
                    }

                    break;
                case YamlAppendOperation append when !Contains(current, append):
                    patch.Add(AppendOrReplace(current, append));
                    keys.Add(append.Path);
                    break;
            }
        }

        // Keys of the old answers that the new ones do not write any more.
        HashSet<string> kept = [.. after.Select(OperationKey)];
        foreach (YamlPatchOperation operation in before.Where(operation => !kept.Contains(OperationKey(operation))))
        {
            string? path = operation switch { YamlSetOperation set => set.Path, YamlAddOperation add => $"{add.Path}.{add.Key}", _ => null };
            if (path is not null && current.Has(path) && !patch.OfType<YamlRemoveOperation>().Any(remove => remove.Path == path))
            {
                patch.Add(new YamlRemoveOperation(path));
                keys.Add($"{path} removed");
            }
        }

        // A service that was set up and is not ticked any more: its keys go.
        foreach (ISetupService service in SetupServices.Selected(old).Where(service => !service.Later && !SetupServices.Selected(updated).Contains(service)))
        {
            if (service.OwnedPaths.Count == 0)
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

    private static string OperationKey(YamlPatchOperation operation) => operation switch
    {
        YamlAddOperation add => $"{add.Path}.{add.Key}",
        YamlAppendOperation append => $"{append.Path}+{ConfigValues.Plain(append.Value)?.ToString()}",
        _ => operation.Path,
    };

    private static bool Contains(ConfigDocument current, YamlAppendOperation append) =>
        current.Items(append.Path).Any(item => ConfigValues.Same(ConfigValues.FromNode(item.Node("")!), append.Value));

    // An entry of the list with the same name is changed in place; otherwise the entry is added.
    private static YamlPatchOperation AppendOrReplace(ConfigDocument current, YamlAppendOperation append)
    {
        if (ConfigValues.Plain(append.Value) is IDictionary<string, object?> entry && entry.TryGetValue("name", out object? name))
        {
            int index = 0;
            foreach (ConfigDocument item in current.Items(append.Path))
            {
                if (item.Text("name") == name?.ToString())
                    return new YamlSetOperation($"{append.Path}[{index}]", append.Value);
                index++;
            }
        }

        return append;
    }

    private Result<bool> PlanServiceFiles(SetupDraft updated, SetupFileOwner owner, UnixFileMode mode, List<(SetupFile File, string What)> writes)
    {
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
            foreach (string key in new[] { "url", "description", "authTokenSecret" })
            {
                if (wanted.Text(key) == existingFile.Text(key))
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

        // Home Assistant's MCP server follows the address of Home Assistant.
        if (updated.HaUrl.Length > 0)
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

    private void PlanCompose(ExistingInstall existing, SetupDraft updated, string tag, List<(SetupFile File, string What)> writes, List<string> notApplied)
    {
        string before = ComposeRenderer.ComposeOf(tag, existing.Draft);
        string after = ComposeRenderer.Compose(updated, tag);
        if (Same(before, after))
            return;

        if (Same(existing.ComposeText, before))
        {
            writes.Add((new SetupFile("compose.yaml", after, SetupFileOwner.Operator, ReadableFile), "compose.yaml"));
            return;
        }

        // The operator edited the file: it stays, and the new one is next to it.
        writes.Add((new SetupFile("compose.yaml.new", after, SetupFileOwner.Operator, ReadableFile), "compose.yaml.new (compose.yaml was edited and is unchanged)"));
        notApplied.Add($"compose.yaml was edited, so it is unchanged and these settings do not apply until you merge them from compose.yaml.new:{Environment.NewLine}{Diff(before, after)}{Environment.NewLine}"
            + "Merge them (diff compose.yaml compose.yaml.new), or replace the file with compose.yaml.new, then run: docker compose up -d");
    }

    private void PlanCaddyfile(SetupDraft old, SetupDraft updated, List<(SetupFile File, string What)> writes, List<string> notApplied)
    {
        string before = old.CaddyDomain.Length > 0 ? ComposeRenderer.Caddyfile(old) : "";
        string after = updated.CaddyDomain.Length > 0 ? ComposeRenderer.Caddyfile(updated) : "";
        string path = Path.Combine(root, ComposeRenderer.CaddyfilePath);
        if (Same(before, after) || after.Length == 0)
            return;

        if (!File.Exists(path) || Same(File.ReadAllText(path), before))
        {
            writes.Add((new SetupFile(ComposeRenderer.CaddyfilePath, after, SetupFileOwner.Operator, ReadableFile), ComposeRenderer.CaddyfilePath));
            return;
        }

        writes.Add((new SetupFile($"{ComposeRenderer.CaddyfilePath}.new", after, SetupFileOwner.Operator, ReadableFile), $"{ComposeRenderer.CaddyfilePath}.new (the Caddyfile was edited and is unchanged)"));
        notApplied.Add($"{ComposeRenderer.CaddyfilePath} was edited, so it is unchanged; the new one is in {ComposeRenderer.CaddyfilePath}.new.");
    }

    // compose.yaml, the Caddyfile and config/ as they are now, in backups/<stamp>/ (the layout update.sh uses).
    private string Backup(ExistingInstall existing)
    {
        string relative = $"backups/{now().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}";
        void Copy(string path, string text) =>
            writer.Write(new SetupFile($"{relative}/{path}", text, SetupFileOwner.Operator, ReadableFile), overwrite: true);

        Copy("compose.yaml", existing.ComposeText);
        string caddy = Path.Combine(root, ComposeRenderer.CaddyfilePath);
        if (File.Exists(caddy))
            Copy(ComposeRenderer.CaddyfilePath, File.ReadAllText(caddy));
        string config = Path.Combine(root, "config");
        foreach (string path in Directory.EnumerateFiles(config, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            Copy($"config/{Path.GetRelativePath(config, path).Replace('\\', '/')}", File.ReadAllText(path));
        return relative;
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

    // The image tag is not compared: an update changes it, a change of settings does not.
    private static bool Same(string left, string right) => Normalize(left) == Normalize(right);

    private static string Normalize(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n'), @"marshal:\S+", "marshal:TAG", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static string Diff(string before, string after) =>
        string.Join(Environment.NewLine, LineDiff.Compute(before, after).Where(line => line.Kind != LineDiffKind.Equal).Select(line => (line.Kind == LineDiffKind.Added ? "  + " : "  - ") + line.Text));
}
