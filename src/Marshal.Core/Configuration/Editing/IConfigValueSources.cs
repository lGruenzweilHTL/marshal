namespace Marshal.Core.Configuration.Editing;

/// <summary>Where the value of one <c>marshal.yaml</c> key comes from, and which keys need a restart to apply.</summary>
public interface IConfigValueSources
{
    /// <summary>The source of a configuration key (<c>:</c> separated, case-insensitive): an environment variable wins over the file, the file over the default.</summary>
    ConfigValueSource Source(string key);

    /// <summary>Every key set by <c>marshal.yaml</c> or an environment variable at startup, sorted.</summary>
    IReadOnlyList<ConfigValueSource> Sources();

    /// <summary>The keys whose value in <c>marshal.yaml</c> now differs from the value the process started with (changed, added or removed), sorted.</summary>
    IReadOnlyList<string> RestartPending();
}

/// <summary>Where a value comes from.</summary>
public enum ConfigValueOrigin
{
    /// <summary>Nothing sets the key: the built-in default applies.</summary>
    Default,

    /// <summary><c>marshal.yaml</c> sets the key.</summary>
    File,

    /// <summary>An environment variable sets the key.</summary>
    Variable,
}

/// <summary>The source of one key.</summary>
/// <param name="Key">The key with <c>:</c> separators, as written in the file (<c>http:pathBase</c>).</param>
/// <param name="Origin">Where the value comes from.</param>
/// <param name="Variable">The environment variable name for <see cref="ConfigValueOrigin.Variable"/>, else <c>null</c>.</param>
public sealed record ConfigValueSource(string Key, ConfigValueOrigin Origin, string? Variable);
