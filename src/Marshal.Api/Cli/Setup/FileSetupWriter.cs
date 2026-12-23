using Marshal.Abstractions;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Writes the setup files below one folder. A file is created with its final mode (never readable first) in a temporary
/// file that replaces the target in one step. Secret files go to the image's user, everything else to the operator
/// (<paramref name="hostUid"/>, when given); the shared config tree belongs to <paramref name="hostGid"/> (else the image's group). <paramref name="chown"/> is the seam for the privileged owner change; when it
/// fails the writer keeps going and reports the command the operator has to run.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
internal sealed class FileSetupWriter(string root, int? hostUid, ImageUser imageUser, Func<string, int, int, bool> chown, int? hostGid = null) : ISetupWriter
{
    private const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode SharedDirectory = PrivateDirectory | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    // The group of the image's user may change the folder, and what is created in it keeps that group (setgid).
    private const UnixFileMode GroupWritableDirectory = SharedDirectory | UnixFileMode.GroupWrite | UnixFileMode.SetGroup;

    private readonly string _root = Path.GetFullPath(root);

    // The group of the shared tree: the host user's primary group, or Marshal's own for an install as root.
    private int SharedGroup => hostGid is > 0 ? hostGid.Value : imageUser.Gid;

    public bool Exists(string path) => File.Exists(Resolve(path));

    public Result<IReadOnlyList<string>> Write(SetupFile file, bool overwrite) =>
        Store(file.Path, file.Owner, file.Mode, System.Text.Encoding.UTF8.GetBytes(file.Content), overwrite);

    public Result<IReadOnlyList<string>> Copy(string source, string target, SetupFileOwner owner, UnixFileMode mode)
    {
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(Resolve(source));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return Result.Failure<IReadOnlyList<string>>(new Error("setup.copy", $"{source} cannot be read: {failure.Message}", ErrorType.Failure));
        }

        return Store(target, owner, mode, bytes, overwrite: true);
    }

    private Result<IReadOnlyList<string>> Store(string path, SetupFileOwner owner, UnixFileMode mode, byte[] content, bool overwrite)
    {
        try
        {
            return StoreCore(path, owner, mode, content, overwrite);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return Result.Failure<IReadOnlyList<string>>(new Error("setup.io", $"{path} cannot be written: {failure.Message}", ErrorType.Failure));
        }
    }

    // Creates the file with its final mode in a temporary file that replaces the target in one step.
    private Result<IReadOnlyList<string>> StoreCore(string path, SetupFileOwner owner, UnixFileMode mode, byte[] content, bool overwrite)
    {
        string target = Resolve(path);
        if (!target.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return Result.Failure<IReadOnlyList<string>>(new Error("setup.path", $"{path} is outside the output folder.", ErrorType.Validation));
        if (!overwrite && File.Exists(target))
            return Result.Failure<IReadOnlyList<string>>(new Error("setup.exists", $"{path} exists.", ErrorType.Conflict));

        List<string> notes = [];
        CreateFolders(Path.GetDirectoryName(target)!, path.StartsWith("secrets/", StringComparison.Ordinal), notes);
        if (owner == SetupFileOwner.Shared)
            ShareFolders(Path.GetDirectoryName(target)!, notes);

        string temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = mode }))
                stream.Write(content);

            // The umask can have removed bits at creation.
            File.SetUnixFileMode(temporary, mode);
            File.Move(temporary, target, overwrite: true);
            SetOwner(target, path, owner, notes);
        }
        finally
        {
            File.Delete(temporary);
        }

        return notes;
    }

    public Result<bool> Delete(string path)
    {
        string target = Resolve(path);
        if (!target.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return Result.Failure<bool>(new Error("setup.path", $"{path} is outside the output folder.", ErrorType.Validation));

        try
        {
            File.Delete(target);
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return Result.Failure<bool>(new Error("setup.io", $"{path} cannot be deleted: {failure.Message}", ErrorType.Failure));
        }
    }

    public Result<IReadOnlyList<string>> ShareTree(string folder)
    {
        string top = Resolve(folder);
        if (!top.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !Directory.Exists(top))
            return Result.Failure<IReadOnlyList<string>>(new Error("setup.path", $"{folder} is not a folder of the output folder.", ErrorType.Validation));

        int uid = hostUid ?? SystemOwnership.KeepOwner;
        bool failed = false;
        foreach (string path in new[] { top }.Concat(Directory.EnumerateFileSystemEntries(top, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)))
        {
            bool directory = Directory.Exists(path);
            try
            {
                failed |= !chown(path, uid, SharedGroup);

                // After the owner: a change of owner can clear setgid.
                File.SetUnixFileMode(path, directory ? GroupWritableDirectory : File.GetUnixFileMode(path) | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
            }
            catch (Exception failure) when (failure is UnauthorizedAccessException or IOException)
            {
                failed = true;
            }
        }

        string relative = Path.GetRelativePath(_root, top);
        IReadOnlyList<string> notes = failed
            ? [$"Could not give {relative}/ to group {SharedGroup} with group write; run: sudo chown -R {SystemOwnership.Spec(uid, SharedGroup)} {top} && sudo chmod -R g+w {top} && sudo find {top} -type d -exec chmod g+s {{}} +"]
            : [];
        return Result.Success(notes);
    }

    private string Resolve(string path) => Path.GetFullPath(Path.Combine(_root, path));

    private void CreateFolders(string folder, bool isSecretFolder, List<string> notes)
    {
        var missing = new Stack<string>();
        for (string? current = folder; current is not null && current.Length > _root.Length && !Directory.Exists(current); current = Path.GetDirectoryName(current))
            missing.Push(current);

        if (!Directory.Exists(_root))
            Directory.CreateDirectory(_root);

        foreach (string directory in missing)
        {
            // The secrets folder is closed to others; Docker (root) still mounts the files in it.
            Directory.CreateDirectory(directory, isSecretFolder ? PrivateDirectory : SharedDirectory);
            File.SetUnixFileMode(directory, isSecretFolder ? PrivateDirectory : SharedDirectory);
            if (hostUid is { } uid && !chown(directory, uid, uid))
                notes.Add($"Could not set the owner of {Path.GetRelativePath(_root, directory)}; run: sudo chown {uid}:{uid} {directory}");
        }
    }

    // Every folder from the top of the shared tree (the first level below the output folder) down to the file's folder.
    private void ShareFolders(string folder, List<string> notes)
    {
        string relative = Path.GetRelativePath(_root, folder);
        string[] segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        string current = _root;
        foreach (string segment in segments)
        {
            current = Path.Combine(current, segment);
            int uid = hostUid ?? SystemOwnership.KeepOwner;
            if (!chown(current, uid, SharedGroup))
                notes.Add($"Could not set the group of {Path.GetRelativePath(_root, current)}; run: sudo chown {SystemOwnership.Spec(uid, SharedGroup)} {current} && sudo chmod 2775 {current}");

            // After the owner: a change of owner can clear setgid.
            File.SetUnixFileMode(current, GroupWritableDirectory);
        }
    }

    private void SetOwner(string path, string relative, SetupFileOwner fileOwner, List<string> notes)
    {
        (int uid, int gid)? owner = fileOwner switch
        {
            SetupFileOwner.Application => (imageUser.Uid, imageUser.Gid),
            SetupFileOwner.Shared => (hostUid ?? SystemOwnership.KeepOwner, SharedGroup),
            _ => hostUid is { } host ? (host, host) : null,
        };
        if (owner is not { } target || chown(path, target.uid, target.gid))
            return;

        // Without root a secret stays owned by the caller; the container's user then cannot read it until this is run.
        notes.Add($"Could not set the owner of {relative}; run: sudo chown {SystemOwnership.Spec(target.uid, target.gid)} {Path.Combine(_root, relative)}");
    }
}
