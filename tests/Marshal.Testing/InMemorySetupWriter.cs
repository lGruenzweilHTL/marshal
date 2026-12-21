using Marshal.Abstractions;
using Marshal.Abstractions.Setup;

namespace Marshal.Testing;

/// <summary>Collects the files a setup writes instead of touching the disk.</summary>
public sealed class InMemorySetupWriter : ISetupWriter
{
    /// <summary>The files written, by relative path.</summary>
    public Dictionary<string, SetupFile> Files { get; } = new(StringComparer.Ordinal);

    public bool Exists(string path) => Files.ContainsKey(path);

    public Result<IReadOnlyList<string>> Write(SetupFile file, bool overwrite)
    {
        if (!overwrite && Files.ContainsKey(file.Path))
            return Result.Failure<IReadOnlyList<string>>(new Error("setup.exists", $"{file.Path} exists.", ErrorType.Conflict));

        Files[file.Path] = file;
        return Result.Success<IReadOnlyList<string>>([]);
    }
}
