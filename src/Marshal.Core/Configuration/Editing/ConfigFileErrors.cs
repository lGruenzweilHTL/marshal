using Marshal.Abstractions;

namespace Marshal.Core.Configuration.Editing;

/// <summary>Stable error codes of the file store and the history (<c>config.*</c>, see the config editing API).</summary>
public static class ConfigFileErrors
{
    /// <summary>The path is unsafe (absolute, <c>..</c>, hidden segment) or resolves outside the config directory.</summary>
    public const string InvalidPath = "config.invalid_path";

    /// <summary>The file on disk no longer has the version the change was based on.</summary>
    public const string Conflict = "config.conflict";

    /// <summary>The config directory is not writable.</summary>
    public const string ReadOnly = "config.read_only";

    /// <summary>The file or history copy does not exist.</summary>
    public const string NotFound = "config.not_found";

    /// <summary>Reading or writing failed for another reason.</summary>
    public const string Io = "config.io_failed";

    internal static Error Invalid(string path) =>
        new(InvalidPath, $"'{Display(path)}' is not a file path inside the config directory.", ErrorType.Validation);

    internal static Error Stale(string path) =>
        new(Conflict, $"'{Display(path)}' changed on disk since it was read.", ErrorType.Conflict);

    internal static Error NotWritable() =>
        new(ReadOnly, "The config directory is not writable.", ErrorType.Conflict);

    internal static Error Missing(string path) =>
        new(NotFound, $"'{Display(path)}' does not exist.", ErrorType.NotFound);

    internal static Error Failed(string path, Exception exception) =>
        new(Io, $"'{Display(path)}' could not be written: {exception.GetType().Name}.", ErrorType.Failure);

    // A path may be user input; keep the message to a single printable line.
    private static string Display(string path) => new([.. path.Take(200).Select(character => char.IsControl(character) ? '?' : character)]);
}
