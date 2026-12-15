using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>
/// <see cref="IYamlPatcher"/> on YamlDotNet's parser events. It finds the nodes with their character ranges, replaces
/// exactly those ranges and leaves every other character alone. Each result is parsed again and compared with what
/// the operation should have produced; a mismatch returns a failure and never wrong text.
/// </summary>
public sealed class YamlTextPatcher : IYamlPatcher
{
    /// <inheritdoc />
    public Result<string> Apply(string text, IReadOnlyList<YamlPatchOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(operations);

        string current = text;
        foreach (YamlPatchOperation operation in operations)
        {
            Result<string> next = ApplyOne(current, operation);
            if (next.IsFailure)
                return next;
            current = next.Value;
        }

        return current;
    }

    /// <inheritdoc />
    public Result<IReadOnlyList<string>> FindRawOnlyPaths(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Result<YamlSyntaxTree> parsed = YamlSyntaxTree.Parse(text);
        if (parsed.IsFailure)
            return parsed.Error;

        var paths = new List<string>();
        if (parsed.Value.Root.HasProperties || parsed.Value.Root.RawOnly)
            paths.Add(string.Empty);
        else
            Collect(parsed.Value.Root, [], paths);
        return paths;
    }

    private static void Collect(YamlNode node, List<YamlPathSegment> path, List<string> paths)
    {
        switch (node.Kind)
        {
            case YamlNodeKind.Mapping:
                foreach (YamlEntry entry in node.Entries)
                {
                    if (!entry.Key.IsScalar)
                    {
                        AddPath(paths, path);
                        continue;
                    }

                    path.Add(YamlPathSegment.ForKey(entry.Key.Text));
                    if (entry.RawOnly || entry.Key.HasProperties || entry.Value.HasProperties || entry.Value.RawOnly)
                        AddPath(paths, path);
                    else
                        Collect(entry.Value, path, paths);
                    path.RemoveAt(path.Count - 1);
                }

                break;
            case YamlNodeKind.Sequence:
                for (int i = 0; i < node.Items.Count; i++)
                {
                    path.Add(YamlPathSegment.ForIndex(i));
                    if (node.Items[i].HasProperties || node.Items[i].RawOnly)
                        AddPath(paths, path);
                    else
                        Collect(node.Items[i], path, paths);
                    path.RemoveAt(path.Count - 1);
                }

                break;
        }
    }

    private static void AddPath(List<string> paths, List<YamlPathSegment> path)
    {
        string formatted = YamlPath.Format(path);
        if (!paths.Contains(formatted))
            paths.Add(formatted);
    }

    private static Result<string> ApplyOne(string text, YamlPatchOperation operation)
    {
        Result<YamlSyntaxTree> parsed = YamlSyntaxTree.Parse(text);
        if (parsed.IsFailure)
            return parsed.Error;

        YamlSyntaxTree tree = parsed.Value;
        Result<IReadOnlyList<YamlPatchPlan>> plans = new YamlPatchPlanner(tree).Plan(operation);
        if (plans.IsFailure)
            return plans.Error;

        Error failure = new(YamlPatchErrorCodes.PatchFailed, $"The change to '{operation.Path}' could not be applied safely; edit the file as text.", ErrorType.Failure);
        foreach (YamlPatchPlan plan in plans.Value)
        {
            if (plan.Edits.Count == 0)
                continue;

            string patched = ApplyEdits(text, plan.Edits);
            if (Verify(tree, patched, plan))
                return patched;
        }

        return failure;
    }

    private static string ApplyEdits(string text, IReadOnlyList<YamlTextEdit> edits)
    {
        string result = text;
        foreach (YamlTextEdit edit in edits.OrderByDescending(e => e.Start))
            result = string.Concat(result.AsSpan(0, edit.Start), edit.Text, result.AsSpan(edit.End));
        return result;
    }

    private static bool Verify(YamlSyntaxTree before, string patched, YamlPatchPlan plan)
    {
        Result<YamlSyntaxTree> after = YamlSyntaxTree.Parse(patched);
        if (after.IsFailure)
            return false;

        if (YamlCanonical.Of(before.Root, plan.SkipPath) != YamlCanonical.Of(after.Value.Root, plan.SkipPath))
            return false;

        YamlNode? changed = YamlCanonical.Find(after.Value.Root, plan.SkipPath);
        if (changed is null)
            return false;

        if (plan.ExpectedValue is not null)
            return YamlCanonical.Of(changed) == plan.ExpectedValue;

        IReadOnlyList<string>? children = YamlCanonical.ChildrenOf(changed);
        return children is not null && plan.ExpectedChildren is not null && children.SequenceEqual(plan.ExpectedChildren);
    }
}
