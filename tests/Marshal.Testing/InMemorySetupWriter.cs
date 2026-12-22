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

    /// <summary>The copies made, as source and target.</summary>
    public List<(string Source, string Target)> Copies { get; } = [];

    public Result<IReadOnlyList<string>> Copy(string source, string target, SetupFileOwner owner, UnixFileMode mode)
    {
        Copies.Add((source, target));
        return Result.Success<IReadOnlyList<string>>([]);
    }

    public Result<bool> Delete(string path) => Files.Remove(path);

    /// <summary>The folders passed to <see cref="ShareTree"/>.</summary>
    public List<string> Shared { get; } = [];

    public Result<IReadOnlyList<string>> ShareTree(string folder)
    {
        Shared.Add(folder);
        return Result.Success<IReadOnlyList<string>>([]);
    }
}
