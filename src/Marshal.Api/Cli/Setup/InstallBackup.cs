using System.Globalization;
using Marshal.Abstractions;
using Marshal.Abstractions.Setup;

namespace Marshal.Api.Cli.Setup;

/// <summary>
/// Copies files of the install to <c>backups/&lt;date&gt;-&lt;time&gt;/</c> (the folder layout <c>update.sh</c> uses) before they are changed.
/// The copy is byte for byte; when any file cannot be copied it fails, so that nothing is changed without its backup.
/// </summary>
internal sealed class InstallBackup(ISetupWriter writer, string root, Func<DateTime> now)
{
    private const UnixFileMode ReadableFile = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
    private const UnixFileMode PrivateFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>The files below <c>config/</c>, relative to the install folder, in a fixed order.</summary>
    public static IEnumerable<string> ConfigFiles(string root)
    {
        string config = Path.Combine(root, "config");
        return Directory.Exists(config)
            ? Directory.EnumerateFiles(config, "*", SearchOption.AllDirectories).Select(path => $"config/{Path.GetRelativePath(config, path).Replace('\\', '/')}").Order(StringComparer.Ordinal)
            : [];
    }

    /// <summary>Copies <paramref name="paths"/> (relative; the ones that do not exist are skipped) and returns the folder, relative to the install.</summary>
    public Result<string> Create(IEnumerable<string> paths)
    {
        string stamp = now().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string relative = $"backups/{stamp}";

        // Two runs in one second must not overwrite each other's backup.
        for (int suffix = 2; Directory.Exists(Path.Combine(root, relative)); suffix++)
            relative = $"backups/{stamp}-{suffix}";

        foreach (string path in paths.Where(path => File.Exists(Path.Combine(root, path))))
        {
            // A secret is copied as private as it is.
            UnixFileMode mode = path.StartsWith("secrets/", StringComparison.Ordinal) ? PrivateFile : ReadableFile;
            Result<IReadOnlyList<string>> copied = writer.Copy(path, $"{relative}/{path}", SetupFileOwner.Operator, mode);
            if (copied.IsFailure)
                return Result.Failure<string>(new Error("setup.backup", $"The backup of {path} to {relative}/ failed ({copied.Error.Message}). Nothing was changed.", ErrorType.Failure));
        }

        return relative;
    }
}
