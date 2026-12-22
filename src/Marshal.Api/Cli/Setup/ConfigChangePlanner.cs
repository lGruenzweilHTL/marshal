using Marshal.Core.Configuration.Editing;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Plans the patch of <c>marshal.yaml</c> for a change of answers (design D12): an operation is applied only when its value
/// differs between the operations of the old answers and those of the new ones, and then it is merged into what the file has.
/// Mappings are merged key by key, lists of entries with a <c>name</c> or <c>id</c> entry by entry; keys and entries the installer
/// does not know (a power switch, macros, role mappings the operator added in the web UI) stay, and only what the old answers
/// wrote and the new ones no longer do is removed.
/// </summary>
internal sealed class ConfigChangePlanner(ConfigDocument current)
{
    private readonly List<YamlPatchOperation> _writes = [];
    private readonly List<string> _mapRemoves = [];
    private readonly List<(string List, int Index)> _listRemoves = [];
    private readonly List<(string List, object? Value)> _appends = [];
    private readonly List<string> _keys = [];

    /// <summary>The patch (writes, then removals, then appended entries) and the keys it touches, for the report.</summary>
    public static (List<YamlPatchOperation> Patch, List<string> Keys) Plan(ConfigDocument current, IReadOnlyList<YamlPatchOperation> before, IReadOnlyList<YamlPatchOperation> after)
    {
        var planner = new ConfigChangePlanner(current);
        planner.Values(before, after);
        planner.Appended(before, after);
        return planner.Result();
    }

    private (List<YamlPatchOperation>, List<string>) Result()
    {
        var patch = new List<YamlPatchOperation>(_writes);
        patch.AddRange(_mapRemoves.Distinct(StringComparer.Ordinal).Select(path => (YamlPatchOperation)new YamlRemoveOperation(path)));
        foreach ((string list, int index) in _listRemoves.Distinct().OrderBy(remove => remove.List, StringComparer.Ordinal).ThenByDescending(remove => remove.Index))
            patch.Add(new YamlRemoveOperation($"{list}[{index}]"));
        patch.AddRange(_appends.Select(append => (YamlPatchOperation)new YamlAppendOperation(append.List, append.Value)));
        return (patch, _keys);
    }

    private sealed record Wanted(bool Absent, object? Value);

    private static Dictionary<string, Wanted> Index(IReadOnlyList<YamlPatchOperation> operations)
    {
        var map = new Dictionary<string, Wanted>(StringComparer.Ordinal);
        foreach (YamlPatchOperation operation in operations)
        {
            switch (operation)
            {
                case YamlSetOperation set:
                    map[set.Path] = new Wanted(false, ConfigValues.Plain(set.Value));
                    break;
                case YamlAddOperation add:
                    map[Join(add.Path, add.Key)] = new Wanted(false, ConfigValues.Plain(add.Value));
                    break;
                case YamlRemoveOperation remove:
                    map[remove.Path] = new Wanted(true, null);
                    break;
            }
        }

        return map;
    }

    private static string Join(string path, string key) => path.Length == 0 ? YamlPath.Escape(key) : $"{path}.{YamlPath.Escape(key)}";

    private void Values(IReadOnlyList<YamlPatchOperation> before, IReadOnlyList<YamlPatchOperation> after)
    {
        Dictionary<string, Wanted> was = Index(before);
        Dictionary<string, Wanted> wants = Index(after);
        foreach ((string path, Wanted want) in wants)
        {
            was.TryGetValue(path, out Wanted? previous);
            if (want.Absent)
            {
                if (previous is not { Absent: true } && current.Has(path))
                    Remove(path);
                continue;
            }

            if (previous is { Absent: false } && ConfigValues.Same(previous.Value, want.Value))
                continue;

            Merge(path, current.Has(path) ? current.Plain(path) : Missing, previous is { Absent: false } ? previous.Value : Missing, want.Value);
        }

        // What the old answers wrote and the new ones do not.
        foreach ((string path, Wanted previous) in was.Where(pair => !wants.ContainsKey(pair.Key)))
        {
            if (!previous.Absent && current.Has(path))
                Remove(path);
        }
    }

    private static readonly object Missing = new();

    private void Remove(string path)
    {
        _mapRemoves.Add(path);
        _keys.Add($"{path} removed");
    }

    private void Write(string path, object? value)
    {
        _writes.Add(new YamlSetOperation(path, value));
        _keys.Add(path);
    }

    // Brings the value at path to wanted, touching only what differs between old and wanted.
    private void Merge(string path, object? now, object? old, object? wanted)
    {
        if (now == Missing)
        {
            Write(path, wanted);
            return;
        }

        if (wanted is IDictionary<string, object?> wantedMap && now is IDictionary<string, object?> nowMap)
        {
            var oldMap = old as IDictionary<string, object?>;
            foreach ((string key, object? value) in wantedMap)
            {
                bool inOld = oldMap is not null && oldMap.TryGetValue(key, out _);
                object? previous = inOld ? oldMap![key] : Missing;
                if (inOld && ConfigValues.Same(previous, value))
                    continue;
                bool inFile = nowMap.TryGetValue(key, out object? present);
                if (!inOld && inFile && ConfigValues.Same(present, value))
                    continue;
                Merge(Join(path, key), inFile ? present : Missing, previous, value);
            }

            if (oldMap is not null)
            {
                foreach (string key in oldMap.Keys.Where(key => !wantedMap.ContainsKey(key) && nowMap.ContainsKey(key)))
                    Remove(Join(path, key));
            }

            return;
        }

        if (wanted is IList<object?> wantedList && now is IList<object?> nowList && old is not string && Identity(wantedList, old as IList<object?>) is { } identity)
        {
            MergeEntries(path, nowList, old as IList<object?> ?? [], wantedList, identity);
            return;
        }

        if (!ConfigValues.Same(now, wanted))
            Write(path, wanted);
    }

    // "name" or "id" when every entry the installer knows of has it: such a list is merged entry by entry.
    private static string? Identity(IList<object?> wanted, IList<object?>? old)
    {
        List<object?> known = [.. wanted, .. old ?? []];
        if (known.Count == 0)
            return null;
        foreach (string key in new[] { "name", "id" })
        {
            if (known.All(entry => entry is IDictionary<string, object?> map && map.TryGetValue(key, out object? value) && value is string))
                return key;
        }

        return null;
    }

    private void MergeEntries(string path, IList<object?> now, IList<object?> old, IList<object?> wanted, string identity)
    {
        static string? IdOf(object? entry, string identity) => entry is IDictionary<string, object?> map && map.TryGetValue(identity, out object? id) ? id as string : null;
        int IndexInFile(string id) => now.ToList().FindIndex(entry => IdOf(entry, identity) == id);

        foreach (object? entry in wanted)
        {
            string id = IdOf(entry, identity)!;
            object? previous = old.FirstOrDefault(candidate => IdOf(candidate, identity) == id);
            bool inOld = previous is not null;
            if (inOld && ConfigValues.Same(previous, entry))
                continue;

            int index = IndexInFile(id);
            if (index < 0)
            {
                _appends.Add((path, entry));
                _keys.Add($"{path} + {id}");
            }
            else if (!ConfigValues.Same(now[index], entry) || inOld)
            {
                Merge($"{path}[{index}]", now[index], inOld ? previous : Missing, entry);
            }
        }

        HashSet<string?> kept = [.. wanted.Select(entry => IdOf(entry, identity))];
        foreach (object? entry in old.Where(entry => !kept.Contains(IdOf(entry, identity))))
        {
            int index = IndexInFile(IdOf(entry, identity)!);
            if (index >= 0)
            {
                _listRemoves.Add((path, index));
                _keys.Add($"{path} - {IdOf(entry, identity)}");
            }
        }
    }

    // Entries the answers append to a list (the providers of auth.providers), found again by their name.
    private void Appended(IReadOnlyList<YamlPatchOperation> before, IReadOnlyList<YamlPatchOperation> after)
    {
        // An entry the old answers appended to a list that the new ones do not append to at all (single sign-on turned off).
        foreach (IGrouping<string, YamlAppendOperation> gone in before.OfType<YamlAppendOperation>().GroupBy(append => append.Path, StringComparer.Ordinal).Where(group => !after.OfType<YamlAppendOperation>().Any(append => append.Path == group.Key)))
        {
            List<object?> entries = [.. gone.Select(append => ConfigValues.Plain(append.Value))];
            if (entries.All(entry => entry is IDictionary<string, object?> map && map.ContainsKey("name")))
                MergeEntries(gone.Key, current.Plain(gone.Key) as List<object?> ?? [], entries, [], "name");
        }

        foreach (IGrouping<string, YamlAppendOperation> group in after.OfType<YamlAppendOperation>().GroupBy(append => append.Path, StringComparer.Ordinal))
        {
            List<object?> was = [.. before.OfType<YamlAppendOperation>().Where(append => append.Path == group.Key).Select(append => ConfigValues.Plain(append.Value))];
            List<object?> wanted = [.. group.Select(append => ConfigValues.Plain(append.Value))];
            List<object?> now = current.Plain(group.Key) as List<object?> ?? [];
            if (wanted.All(entry => entry is IDictionary<string, object?> map && map.ContainsKey("name")))
            {
                MergeEntries(group.Key, now, was, wanted, "name");
                continue;
            }

            foreach (object? entry in wanted.Where(entry => !now.Any(item => ConfigValues.Same(item, entry))))
            {
                _appends.Add((group.Key, entry));
                _keys.Add(group.Key);
            }
        }
    }
}
