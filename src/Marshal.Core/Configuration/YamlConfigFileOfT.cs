using Marshal.Abstractions;
using Marshal.Core.Configuration.Editing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Marshal.Core.Configuration;

/// <summary>
/// A hot-reloaded YAML file under <c>/config</c>. Every load is secret-scanned and validated; a reload that fails
/// keeps the previous value and records the error. A failing first load fails startup.
/// </summary>
/// <typeparam name="T">Bound type; keys are camelCase property names, unknown keys are errors.</typeparam>
public sealed partial class YamlConfigFile<T> : IOptionsMonitor<T>, IDisposable
    where T : class, new()
{
    private static readonly TimeSpan _settleTime = TimeSpan.FromMilliseconds(500);

    private readonly string _path;
    private readonly IConfigSecretScanner _scanner;
    private readonly Func<T, Result> _validate;
    private readonly ILogger _logger;
    private readonly IConfigWatcher? _watcher;
    private readonly string _filter;
    private readonly IDisposable? _ownedWatcher;
    private readonly List<Action<T, string?>> _listeners = [];
    private readonly Lock _lock = new();
    private readonly Lock _reloadLock = new();
    private Timer? _settle;
    private bool _hasContent;
    private IDisposable? _watch;
    private bool _readHadContent;
    private bool _readEmptyFile;
    private T _current = new();

    internal YamlConfigFile(string path, IConfigSecretScanner scanner, Func<T, Result> validate, ILogger logger, IConfigWatcher? watcher, string filter, IDisposable? ownedWatcher)
    {
        _path = Path.GetFullPath(path);
        _scanner = scanner;
        _validate = validate;
        _logger = logger;
        _watcher = watcher;
        _filter = filter;
        _ownedWatcher = ownedWatcher;
    }

    /// <summary>File name, for error messages.</summary>
    public string FileName => Path.GetFileName(_path);

    /// <inheritdoc />
    public T CurrentValue
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <summary>Error of the last failed reload, or null when the last load succeeded.</summary>
    public string? LastError { get; private set; }

    internal Result Initialize()
    {
        Result<T> first = Read();
        if (first.IsFailure)
            return first;

        _current = first.Value;
        _hasContent = _readHadContent;
        Watch();
        return Result.Success();
    }

    /// <inheritdoc />
    public T Get(string? name) => CurrentValue;

    /// <inheritdoc />
    public IDisposable? OnChange(Action<T, string?> listener)
    {
        lock (_lock)
        {
            _listeners.Add(listener);
        }

        return new Subscription(() =>
        {
            lock (_lock)
            {
                _listeners.Remove(listener);
            }
        });
    }

    /// <summary>Reads the file again. On failure the previous value stays active.</summary>
    public Result Reload() => Reload(settleEmptyFile: false);

    private Result Reload(bool settleEmptyFile)
    {
        // One reload at a time, so a slow reader cannot apply its older text after a newer one.
        lock (_reloadLock)
        {
            Result<T> result = Read();

            // A writer that truncates first and writes after (File.WriteAllText, most editors) is seen as an empty
            // file for a moment. Applying it would drop the previous values, and a broken text written right after
            // could never bring them back. The write raises its own change, so wait for it; a file that stays empty
            // is applied after the settle time. Decided on the text just read, not on a separate look at the file.
            if (settleEmptyFile && _hasContent && _readEmptyFile)
            {
                _settle ??= new Timer(_ => Reload(), null, Timeout.Infinite, Timeout.Infinite);
                _settle.Change(_settleTime, Timeout.InfiniteTimeSpan);
                return Result.Success();
            }

            if (result.IsFailure)
            {
                LastError = result.Error.Message;
                LogReloadFailed(_logger, FileName, result.Error.Message);
                return result;
            }

            List<Action<T, string?>> listeners;
            lock (_lock)
            {
                _current = result.Value;
                _hasContent = _readHadContent;
                listeners = [.. _listeners];
            }

            LastError = null;
            LogReloaded(_logger, FileName);
            foreach (Action<T, string?> listener in listeners)
                listener(result.Value, Options.DefaultName);

            return Result.Success();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _watch?.Dispose();
        _settle?.Dispose();
        _ownedWatcher?.Dispose();
    }

    private Result<T> Read()
    {
        _readHadContent = false;
        _readEmptyFile = false;
        if (!File.Exists(_path))
            return new T();

        string yaml;
        try
        {
            yaml = File.ReadAllText(_path);
        }
        catch (IOException exception)
        {
            return new Error("config.unreadable", $"{FileName}: {exception.Message}", ErrorType.Failure);
        }

        _readHadContent = yaml.Length > 0;
        _readEmptyFile = yaml.Length == 0;
        ConfigTextValidation<T> validation = YamlConfigFile.ValidateText(FileName, yaml, _scanner, _validate);
        return validation.IsValid ? validation.Value! : validation.Failure!;
    }

    /// <summary>Checks <paramref name="yaml"/> with this file's scanner and validation, as a reload of that text would.</summary>
    public ConfigTextValidation<T> ValidateText(string yaml) => YamlConfigFile.ValidateText(FileName, yaml, _scanner, _validate);

    private void Watch()
    {
        if (_watcher is null)
            return;

        IChangeToken token = _watcher.Watch(_filter);
        _watch = token.RegisterChangeCallback(_ => OnFileChanged(), null);
    }

    // Watch again before reading, so a change made while reloading triggers another reload instead of being lost.
    private void OnFileChanged()
    {
        _watch?.Dispose();
        Watch();
        Reload(settleEmptyFile: true);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Reload of {File} failed, keeping the previous configuration: {Error}")]
    private static partial void LogReloadFailed(ILogger logger, string file, string error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reloaded {File}")]
    private static partial void LogReloaded(ILogger logger, string file);

    private sealed class Subscription(Action dispose) : IDisposable
    {
        public void Dispose() => dispose();
    }
}
