using Marshal.Abstractions;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Writes the rendered files through the writer and never overwrites by itself: for the main files (<c>compose.yaml</c>,
/// <c>update.sh</c>, <c>config/marshal.yaml</c>, secret files) it asks per file, the other example files are kept, unless
/// <paramref name="force"/> is set.
/// </summary>
internal sealed class SetupInstaller(ISetupWriter writer, ISetupPrompter prompter, bool force)
{
    public SetupOutcome Install(IReadOnlyList<SetupFile> files)
    {
        List<string> written = [];
        List<string> kept = [];
        List<string> notes = [];
        foreach (SetupFile file in files)
        {
            bool overwrite = !writer.Exists(file.Path) || force || (IsMain(file) && prompter.Confirm($"overwrite:{file.Path}", $"{file.Path} exists. Overwrite it?", defaultValue: false).Value);
            if (writer.Exists(file.Path) && !overwrite)
            {
                kept.Add(file.Path);
                continue;
            }

            Result<IReadOnlyList<string>> result = writer.Write(file, overwrite);
            if (result.IsFailure)
            {
                notes.Add($"{file.Path}: {result.Error.Message}");
                continue;
            }

            written.Add(file.Path);
            notes.AddRange(result.Value);
        }

        return new SetupOutcome(written, kept, notes);
    }

    private static bool IsMain(SetupFile file) =>
        file.Path is "compose.yaml" or "update.sh" or "config/marshal.yaml" || file.Path.StartsWith("secrets/", StringComparison.Ordinal);
}
