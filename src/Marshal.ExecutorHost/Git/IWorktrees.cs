using System.Diagnostics;
using System.Text;
using Marshal.ExecutorHost.Sessions;

namespace Marshal.ExecutorHost.Git;

/// <summary>
/// One standalone clone and branch per session. The sandbox may write anything into the clone, so the host never runs
/// git with the clone as its repository.
/// </summary>
public interface IWorktrees
{
    /// <summary>
    /// Creates a new <paramref name="branch"/> from <paramref name="baseBranch"/> (default: the current branch) and a clone
    /// of only that branch at <paramref name="path"/>, without a remote. Returns the base commit.
    /// </summary>
    Task<string> CreateAsync(string repository, string path, string branch, string? baseBranch, CancellationToken cancellationToken);

    /// <summary>
    /// Commits the files of the clone at <paramref name="path"/> to <paramref name="branch"/> of the repository and
    /// returns the diff against <paramref name="baseRef"/>. Nested repositories are left out.
    /// </summary>
    Task<CollectedChanges> CommitAndDiffAsync(string repository, string path, string branch, string baseRef, string message, CancellationToken cancellationToken);

    /// <summary>Deletes the clone, and its branch when <paramref name="deleteBranch"/> is set.</summary>
    Task RemoveAsync(string repository, string path, string branch, bool deleteBranch, CancellationToken cancellationToken);

    /// <summary>
    /// Merges <paramref name="branch"/> into the branch it was created from (a merge commit; nothing is pushed) and
    /// deletes it. A conflict, or a base branch that moved meanwhile, changes nothing.
    /// </summary>
    Task<MergeOutcome> MergeAsync(string repository, string branch, string message, CancellationToken cancellationToken);

    /// <summary>Deletes <paramref name="branch"/>; false when it does not exist.</summary>
    Task<bool> DeleteBranchAsync(string repository, string branch, CancellationToken cancellationToken);
}

/// <summary>What a session changed.</summary>
/// <param name="Diff">The diff of the session's branch against its base.</param>
/// <param name="NestedRepositories">Folders left out because they are repositories of their own.</param>
public sealed record CollectedChanges(string Diff, IReadOnlyList<string> NestedRepositories);

/// <summary>What a merge did.</summary>
public enum MergeOutcome
{
    Merged,

    /// <summary>The branch does not exist (never created, discarded or already merged).</summary>
    NotFound,

    /// <summary>The branch does not merge cleanly into its base, or the base moved during the merge.</summary>
    Conflict,
}

/// <summary><see cref="IWorktrees"/> through the <c>git</c> CLI (arguments as a list, never a shell).</summary>
public sealed class GitWorktrees : IWorktrees
{
    private const int MaxDiffLength = 1_000_000;

    // The branch a session started from, kept in the repository's config so a merge after a restart finds it
    // (`git branch -D` removes the section with the branch).
    private const string BaseKey = "marshalbase";

    public async Task<string> CreateAsync(string repository, string path, string branch, string? baseBranch, CancellationToken cancellationToken)
    {
        string baseRef = baseBranch ?? (await RunAsync(repository, cancellationToken, "rev-parse", "--abbrev-ref", "HEAD")).Trim();
        string commit = (await RunAsync(repository, cancellationToken, "rev-parse", "--verify", $"{baseRef}^{{commit}}")).Trim();
        await RunAsync(repository, cancellationToken, "branch", "--no-track", branch, commit);
        if (baseRef != "HEAD")
            await RunAsync(repository, cancellationToken, "config", $"branch.{branch}.{BaseKey}", baseRef);

        // --no-local copies the objects instead of linking or borrowing them, so the sandbox needs nothing of the source.
        await RunAsync(repository, cancellationToken, "clone", "-q", "--no-local", "--single-branch", "--branch", branch, "--", repository, path);
        await RunAsync(path, cancellationToken, "remote", "remove", "origin");
        // The agent may commit; the clone has none of the repository's settings.
        await RunAsync(path, cancellationToken, "config", "user.name", "Marshal");
        await RunAsync(path, cancellationToken, "config", "user.email", "marshal@localhost");
        // The reflog names the source.
        Directory.Delete(Path.Combine(path, ".git", "logs"), recursive: true);
        return commit;
    }

    public async Task<CollectedChanges> CommitAndDiffAsync(
        string repository, string path, string branch, string baseRef, string message, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> nested = RemoveNestedRepositories(path);

        // The repository's git directory and an index of its own, with the clone only as files.
        string index = Path.Combine(Path.GetTempPath(), $"marshal-index-{Guid.NewGuid():N}");
        string[] target = [$"--git-dir={Path.Combine(repository, ".git")}", $"--work-tree={path}", "-c", "core.sparseCheckout=false"];
        try
        {
            Task<string> CollectAsync(params string[] arguments) => RunAsync(path, index, [.. target, .. arguments], cancellationToken);

            await CollectAsync("read-tree", baseRef);
            await CollectAsync("add", "-A");
            foreach (string folder in nested)
                await CollectAsync("reset", "-q", baseRef, "--", $":(literal){folder}");

            string tree = (await CollectAsync("write-tree")).Trim();
            if (tree != (await CollectAsync("rev-parse", $"{baseRef}^{{tree}}")).Trim())
            {
                string commit = (await CollectAsync("-c", "user.name=Marshal", "-c", "user.email=marshal@localhost",
                    "commit-tree", tree, "-p", baseRef, "-m", message)).Trim();
                await CollectAsync("update-ref", $"refs/heads/{branch}", commit);
            }
        }
        finally
        {
            File.Delete(index);
        }

        string diff = await RunAsync(repository, cancellationToken, "diff", "--no-ext-diff", "--no-textconv", $"{baseRef}..refs/heads/{branch}");
        return new CollectedChanges(diff.Length <= MaxDiffLength ? diff : diff[..MaxDiffLength] + "\n[diff truncated]\n", nested);
    }

    public async Task RemoveAsync(string repository, string path, string branch, bool deleteBranch, CancellationToken cancellationToken)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
        if (deleteBranch)
            await RunAsync(repository, cancellationToken, "branch", "-D", branch);
    }

    // git opens .gitignore and .gitattributes by name and would block on a named pipe for good, so pipes, sockets and devices
    // go; those in the artifact folder stay for the upload to name. git starts processes in nested repositories, with their configuration. Without their .git they are plain folders,
    // which the caller then leaves as they are in the base. Links are never followed.
    private static List<string> RemoveNestedRepositories(string workTree)
    {
        var found = new List<string>();
        var pending = new Stack<DirectoryInfo>([new DirectoryInfo(workTree)]);
        while (pending.TryPop(out DirectoryInfo? directory))
        {
            bool root = Path.GetRelativePath(workTree, directory.FullName) == ".";
            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
            {
                if (entry.Name == ".git")
                {
                    if (root)
                        continue;
                    if (entry is DirectoryInfo { LinkTarget: null } repository)
                        repository.Delete(recursive: true);
                    else
                        entry.Delete();
                    found.Add(Path.GetRelativePath(workTree, directory.FullName));
                }
                else if (entry is DirectoryInfo { LinkTarget: null } child)
                {
                    pending.Push(child);
                }
                else if (entry.LinkTarget is null && !CloneFiles.IsRegularFile(entry.FullName)
                    && (entry.Name.StartsWith(".git", StringComparison.Ordinal) || !IsArtifact(workTree, entry.FullName)))
                {
                    entry.Delete();
                }
            }
        }

        found.Sort(StringComparer.Ordinal);
        return found;
    }

    private static bool IsArtifact(string workTree, string path) =>
        Path.GetRelativePath(workTree, path).StartsWith(Path.Combine(".marshal", "artifacts") + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    public async Task<MergeOutcome> MergeAsync(string repository, string branch, string message, CancellationToken cancellationToken)
    {
        if (await RevisionAsync(repository, $"refs/heads/{branch}", cancellationToken) is not { } tip)
            return MergeOutcome.NotFound;
        (int configured, string baseName) = await TryRunAsync(repository, cancellationToken, "config", "--get", $"branch.{branch}.{BaseKey}");
        if (configured != 0 || await RevisionAsync(repository, $"refs/heads/{baseName.Trim()}", cancellationToken) is not { } old)
            return MergeOutcome.Conflict;
        string baseRef = $"refs/heads/{baseName.Trim()}";

        // Merge without a working tree, then move the base branch only if it still points where the merge started.
        (int merged, string tree) = await TryRunAsync(repository, cancellationToken, "merge-tree", "--write-tree", old, tip);
        if (merged == 1)
            return MergeOutcome.Conflict;
        if (merged != 0)
            throw new InvalidOperationException("git merge-tree failed.");

        string commit = (await RunAsync(repository, cancellationToken, "-c", "user.name=Marshal", "-c", "user.email=marshal@localhost",
            "commit-tree", FirstLine(tree), "-p", old, "-p", tip, "-m", message)).Trim();
        if ((await TryRunAsync(repository, cancellationToken, "update-ref", "-m", message, baseRef, commit, old)).ExitCode != 0)
            return MergeOutcome.Conflict;

        // When the base branch is checked out in the repository, bring its index and files along.
        (int symbolic, string head) = await TryRunAsync(repository, cancellationToken, "symbolic-ref", "-q", "HEAD");
        if (symbolic == 0 && head.Trim() == baseRef)
            await TryRunAsync(repository, cancellationToken, "read-tree", "-m", "-u", old, commit);

        await RunAsync(repository, cancellationToken, "branch", "-D", branch);
        return MergeOutcome.Merged;
    }

    public async Task<bool> DeleteBranchAsync(string repository, string branch, CancellationToken cancellationToken)
    {
        if (await RevisionAsync(repository, $"refs/heads/{branch}", cancellationToken) is null)
            return false;

        await RunAsync(repository, cancellationToken, "branch", "-D", branch);
        return true;
    }

    private static async Task<string?> RevisionAsync(string repository, string reference, CancellationToken cancellationToken)
    {
        (int exitCode, string output) = await TryRunAsync(repository, cancellationToken, "rev-parse", "--verify", "--quiet", reference);
        return exitCode == 0 ? output.Trim() : null;
    }

    private static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();

    private static Task<string> RunAsync(string directory, CancellationToken cancellationToken, params string[] arguments) =>
        RunAsync(directory, index: null, arguments, cancellationToken);

    private static async Task<string> RunAsync(string directory, string? index, string[] arguments, CancellationToken cancellationToken)
    {
        (int exitCode, string output, string error) = await ExecuteAsync(directory, index, arguments, cancellationToken);
        return exitCode == 0 ? output : throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error.Trim()}");
    }

    private static async Task<(int ExitCode, string Output)> TryRunAsync(string directory, CancellationToken cancellationToken, params string[] arguments)
    {
        (int exitCode, string output, _) = await ExecuteAsync(directory, index: null, arguments, cancellationToken);
        return (exitCode, output);
    }

    private static async Task<(int ExitCode, string Output, string Error)> ExecuteAsync(
        string directory, string? index, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8 };
        if (index is not null)
            start.Environment["GIT_INDEX_FILE"] = index;
        // No hooks, monitors or submodule processes in any call.
        foreach (string argument in (string[])["-c", "core.hooksPath=/dev/null", "-c", "core.fsmonitor=false",
            "-c", "diff.ignoreSubmodules=all", "-c", "submodule.recurse=false", .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("git could not be started.");
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (process.ExitCode, await output, await error);
    }
}
