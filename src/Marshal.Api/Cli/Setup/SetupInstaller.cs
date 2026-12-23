using Marshal.Abstractions;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Writes the rendered files through the writer and never overwrites by itself: for the main files (<c>compose.yaml</c>,
/// <c>update.sh</c>, <c>config/marshal.yaml</c>, secret files) it asks per file, the other example files are kept, unless
/// <paramref name="force"/> is set. A file that is replaced is copied to <c>backups/</c> first (with <paramref name="backup"/>); when the
/// copy fails nothing is written.
/// </summary>
internal sealed class SetupInstaller(ISetupWriter writer, ISetupPrompter prompter, bool force, InstallBackup? backup = null)
{
    public SetupOutcome Install(IReadOnlyList<SetupFile> files)
    {
        List<string> written = [];
        List<string> kept = [];
        List<string> notes = [];

        // Decide first what is replaced, so that all of it is backed up before the first file changes.
        var toWrite = new List<(SetupFile File, bool Overwrite)>();
        foreach (SetupFile file in files)
        {
            bool exists = writer.Exists(file.Path);
            bool overwrite = !exists || force || (IsMain(file) && prompter.Confirm($"overwrite:{file.Path}", $"{file.Path} exists. Overwrite it?", defaultValue: false).Value);
            if (exists && !overwrite)
                kept.Add(file.Path);
            else
                toWrite.Add((file, overwrite));
        }

        string[] replaced = [.. toWrite.Where(item => writer.Exists(item.File.Path)).Select(item => item.File.Path)];
        string? backupFolder = null;
        if (replaced.Length > 0 && backup is not null)
        {
            Result<string> copied = backup.Create(replaced);
            if (copied.IsFailure)
                return new SetupOutcome([], kept, notes, Error: copied.Error.Message);
            backupFolder = copied.Value;
        }

        foreach ((SetupFile file, bool overwrite) in toWrite)
        {
            Result<IReadOnlyList<string>> result = writer.Write(file, overwrite);
            if (result.IsFailure)
            {
                notes.Add($"{file.Path}: {result.Error.Message}");
                continue;
            }

            written.Add(file.Path);
            notes.AddRange(result.Value);
        }

        return new SetupOutcome(written, kept, notes, backupFolder);
    }

    private static bool IsMain(SetupFile file) =>
        file.Path is "compose.yaml" or "update.sh" or "config/marshal.yaml" || file.Path.StartsWith("secrets/", StringComparison.Ordinal);
}
