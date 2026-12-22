using Marshal.Abstractions;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Writes the setup files below one folder. A file is created with its final mode (never readable first) in a temporary
/// file that replaces the target in one step. Secret files go to the image's user, everything else to the operator
/// (<paramref name="hostUid"/>, when given). <paramref name="chown"/> is the seam for the privileged owner change; when it
/// fails the writer keeps going and reports the command the operator has to run.
/// </summary>
[System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
internal sealed class FileSetupWriter(string root, int? hostUid, ImageUser imageUser, Func<string, int, int, bool> chown) : ISetupWriter
{
    private const UnixFileMode PrivateDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode SharedDirectory = PrivateDirectory | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;

    private readonly string _root = Path.GetFullPath(root);

    public bool Exists(string path) => File.Exists(Resolve(path));

    public Result<IReadOnlyList<string>> Write(SetupFile file, bool overwrite)
    {
        string target = Resolve(file.Path);
        if (!target.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            return Result.Failure<IReadOnlyList<string>>(new Error("setup.path", $"{file.Path} is outside the output folder.", ErrorType.Validation));
        if (!overwrite && File.Exists(target))
            return Result.Failure<IReadOnlyList<string>>(new Error("setup.exists", $"{file.Path} exists.", ErrorType.Conflict));

        List<string> notes = [];
        CreateFolders(Path.GetDirectoryName(target)!, file.Path.StartsWith("secrets/", StringComparison.Ordinal), notes);

        string temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = file.Mode }))
            using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
                writer.Write(file.Content);

            // The umask can have removed bits at creation.
            File.SetUnixFileMode(temporary, file.Mode);
            File.Move(temporary, target, overwrite: true);
            SetOwner(target, file, notes);
        }
        finally
        {
            File.Delete(temporary);
        }

        return notes;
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

    private void SetOwner(string path, SetupFile file, List<string> notes)
    {
        (int uid, int gid)? owner = file.Owner == SetupFileOwner.Application ? (imageUser.Uid, imageUser.Gid) : hostUid is { } host ? (host, host) : null;
        if (owner is not { } target || chown(path, target.uid, target.gid))
            return;

        // Without root a secret stays owned by the caller; the container's user then cannot read it until this is run.
        notes.Add($"Could not set the owner of {file.Path}; run: sudo chown {target.uid}:{target.gid} {Path.Combine(_root, file.Path)}");
    }
}
