using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Acornima.Ast;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Jint.Runtime.Interop;
using Marshal.Abstractions;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Http;
using Microsoft.Extensions.Logging;

namespace Marshal.Plugins.Scripting;

/// <summary>
/// One call of a tool function: builds the sandbox, offers the host functions and turns every way a script can end into a
/// result.
/// </summary>
internal sealed partial class ScriptCall
{
    private const string ModuleName = "plugin";
    private const int MaxLogLines = 20;
    private const int MaxMessageLength = 500;

    private static readonly Prepared<Script> _prelude = Engine.PrepareScript(ReadPrelude(), "marshal");

    // Everything else is deleted, so a global that a later Jint version adds is not offered by accident.
    private static readonly HashSet<string> _globals = new(StringComparer.Ordinal)
    {
        "Array", "Boolean", "Date", "Error", "Infinity", "JSON", "Map", "Math", "NaN", "Number", "Object", "RangeError", "RegExp",
        "Set", "String", "Symbol", "SyntaxError", "TypeError", "decodeURIComponent", "encodeURIComponent", "globalThis", "isFinite",
        "isNaN", "parseFloat", "parseInt", "undefined",
    };

    private readonly PluginScript _script;
    private readonly PluginScriptCall _call;
    private readonly PluginLimits _limits;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly CancellationToken _cancellationToken;
    private readonly CallBudget _budget;
    private readonly TimeZoneInfo _timeZone;
    private readonly List<(JsValue Error, Error Cause)> _connectionErrors = [];
    private int _logLines;

    public ScriptCall(PluginScript script, PluginScriptCall call, PluginLimits limits, TimeProvider time, ILogger logger, CancellationToken cancellationToken)
    {
        _script = script;
        _call = call;
        _limits = limits;
        _time = time;
        _logger = logger;
        _cancellationToken = cancellationToken;
        _budget = new CallBudget(limits, cancellationToken);
        _timeZone = TimeZoneInfo.TryFindSystemTimeZoneById(call.TimeZone, out TimeZoneInfo? zone) ? zone : TimeZoneInfo.Utc;
    }

    public Result<string> Run()
    {
        try
        {
            string result = Execute();
            return _budget.Ended is { } ended ? ended
                : Encoding.UTF8.GetByteCount(result) > _limits.ResultBytes ? PluginErrors.OutputTooLarge(_limits.ResultBytes)
                : result;
        }
#pragma warning disable CA1031 // Whatever a script causes ends this call only.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return _budget.Ended ?? Describe(exception);
        }
    }

    private string Execute()
    {
        var engine = new Engine(Configure);
        JsValue prelude = engine.Evaluate(_prelude);
        JsValue run = engine.Call(
            prelude,
            CreateHost(engine),
            JsonSerializer.Serialize(_call.Settings),
            _call.Language,
            _call.TimeZone,
            _limits.TextLength,
            _limits.ResultBytes,
            _limits.ValueDepth);

        foreach (JsValue name in engine.Global.GetOwnPropertyKeys(Types.String | Types.Symbol))
        {
            if (!(name.IsString() && _globals.Contains(name.AsString())) && !engine.Global.Delete(name))
            {
                throw new InvalidOperationException($"The global '{name}' cannot be removed from the sandbox.");
            }
        }

        engine.Modules.Add(ModuleName, builder => builder.AddModule(_script.Module));
        ObjectInstance module = engine.Modules.Import(ModuleName);
        string arguments = _call.Arguments.ValueKind == JsonValueKind.Object ? _call.Arguments.GetRawText() : "{}";
        return engine.Call(run, module.Get(_call.Tool.Name), arguments).AsString();
    }

    private void Configure(Options options)
    {
        options.Constraint(_budget)
            .LimitMemory(_limits.Memory)
            .LimitRecursion(_limits.CallDepth)
            .RegexTimeoutInterval(_limits.RegexTime)
            .MaxArraySize(_limits.ArrayLength)
            .MaxJsonParseDepth(_limits.ValueDepth)
            .DisableStringCompilation()
            .Culture(CultureInfo.InvariantCulture)
            .LocalTimeZone(_timeZone)
            .Strict();
        options.Constraints.StackOverflowGuard = true;
        options.TimeSystem = new ScriptClock(_time, _timeZone);
    }

    private JsObject CreateHost(Engine engine)
    {
        var host = new JsObject(engine);
        Add("send", arguments => Send(engine, arguments[0].AsString()));
        Add("now", _ => TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _timeZone).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture));
        Add("log", arguments => Log(arguments[0].AsString()));
        Add("fail", arguments => Fail(arguments[0].AsString(), arguments[1].AsString()));
        Add("limit", arguments => End(PluginErrors.Limit(arguments[0].AsString())));
        Add("writing", _ =>
        {
            _budget.OutOfMemory = PluginErrors.OutputTooLarge(_limits.ResultBytes);
            return JsValue.Undefined;
        });
        Add("tooLarge", _ => End(PluginErrors.OutputTooLarge(_limits.ResultBytes)));
        return host;

        void Add(string name, Func<JsValue[], JsValue> function) =>
            host.Set(name, new ClrFunction(engine, name, (_, arguments) => function(arguments)));
    }

    private JsObject Send(Engine engine, string json)
    {
        ScriptRequest request = JsonSerializer.Deserialize<ScriptRequest>(json, JsonSerializerOptions.Web)!;
        (string? body, string? contentType) =
            request.Json is not null ? (request.Json, "application/json")
            : request.Form is not null ? (Encode(request.Form), "application/x-www-form-urlencoded")
            : request.Text is not null ? (request.Text, "text/plain")
            : ((string?)null, (string?)null);

        Result<PluginHttpResponse> sent;
        try
        {
            // The script waits on its own thread; nothing else runs there.
            sent = _call.Http.SendAsync(
                new PluginHttpRequest(request.Connection, request.Method, request.Path, Pairs(request.Query), body, contentType, request.Accept),
                _cancellationToken).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
            _budget.End(PluginErrors.Time);
            throw;
        }

        if (sent.IsFailure)
        {
            if (sent.Error.Type != ErrorType.Unavailable)
            {
                _budget.End(sent.Error);
            }

            ObjectInstance error = engine.Intrinsics.Error.Construct(sent.Error.Message);
            _connectionErrors.Add((error, sent.Error));
            throw new JavaScriptException(error);
        }

        var response = new JsObject(engine);
        response.Set("status", sent.Value.Status);
        response.Set("contentType", sent.Value.ContentType is { } type ? new JsString(type) : JsValue.Null);
        response.Set("body", new JsString(Encoding.UTF8.GetString(sent.Value.Body).TrimStart('\uFEFF')));
        return response;
    }

    private static string Encode(string[][] form) =>
        string.Join('&', form.Select(pair => $"{Uri.EscapeDataString(pair[0])}={Uri.EscapeDataString(pair[1])}"));

    private static KeyValuePair<string, string>[] Pairs(string[][] pairs) => [.. pairs.Select(pair => KeyValuePair.Create(pair[0], pair[1]))];

    private JsValue Log(string text)
    {
        if (++_logLines <= MaxLogLines)
        {
            string line = OneLine(text);
            LogScript(_logger, _call.PluginId, _call.Tool.Name, line);
        }

        return JsValue.Undefined;
    }

    private JsValue Fail(string code, string message)
    {
        if (!Code().IsMatch(code))
        {
            LogFailed(_logger, _call.PluginId, _call.Tool.Name, "?", "marshal.fail needs a code of lower case letters, digits and _");
            return End(PluginErrors.Failed(_call.PluginId, _call.Tool.Name));
        }

        string text = OneLine(message);
        LogEnded(_logger, _call.PluginId, _call.Tool.Name, code, text);
        ErrorType type = code switch
        {
            "invalid_arguments" => ErrorType.Validation,
            "unavailable" => ErrorType.Unavailable,
            "not_found" => ErrorType.NotFound,
            _ => ErrorType.Failure,
        };

        // A failed call is not wrapped as untrusted content, so text of an untrusted tool must not be in the error.
        return End(new Error(
            $"{_call.Namespace}.{code}",
            _call.Tool.TrustedOutput && text.Length > 0 ? text : "The plugin ended the call with this error. The log has the details.",
            type));
    }

    private JsValue End(Error error)
    {
        _budget.End(error);
        return JsValue.Undefined;
    }

    private Error Describe(Exception exception)
    {
        switch (exception)
        {
            case JavaScriptException script when _connectionErrors.Find(entry => ReferenceEquals(entry.Error, script.Error)) is { Cause: { } cause }:
                return cause with { Code = $"{_call.Namespace}.unavailable" };
            case JavaScriptException script:
                string line = Line(script);
                string text = OneLine(script.Message);
                LogFailed(_logger, _call.PluginId, _call.Tool.Name, line, text);
                return PluginErrors.Failed(_call.PluginId, _call.Tool.Name);
            case MemoryLimitExceededException or OutOfMemoryException:
                return PluginErrors.Limit("used too much memory");
            case RecursionDepthOverflowException or InsufficientExecutionStackException:
                return PluginErrors.Limit("nested too many calls");
            case RegexMatchTimeoutException:
                return PluginErrors.Limit("ran a regular expression for too long");
            default:
                LogHostFailure(_logger, exception, _call.PluginId, _call.Tool.Name);
                return PluginErrors.Failed(_call.PluginId, _call.Tool.Name);
        }
    }

    /// <summary>The line in the plugin's own file, also when a function of the prelude threw.</summary>
    private static string Line(JavaScriptException exception)
    {
        if (exception.Location.SourceFile == PluginManifest.ScriptFileName)
        {
            return exception.Location.Start.Line.ToString(CultureInfo.InvariantCulture);
        }

        Match frame = Frame().Match(exception.JavaScriptStackTrace ?? "");
        return frame.Success ? frame.Groups[1].Value : "?";
    }

    private static string OneLine(string text)
    {
        string cut = text.Length > MaxMessageLength ? text[..MaxMessageLength] : text;
        return string.Concat(cut.Select(character => char.IsControl(character) ? ' ' : character)).Trim();
    }

    private static string ReadPrelude()
    {
        using Stream stream = typeof(ScriptCall).Assembly.GetManifestResourceStream("prelude.js")
            ?? throw new InvalidOperationException("The prelude is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed record ScriptRequest(string Connection, string Method, string Path, string[][] Query, string? Accept, string? Json, string[][]? Form, string? Text);

    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex Code();

    [GeneratedRegex(@"plugin\.js:(\d+)")]
    private static partial Regex Frame();

    [LoggerMessage(Level = LogLevel.Information, Message = "Plugin {Plugin}, tool {Tool}: {Text}")]
    private static partial void LogScript(ILogger logger, string plugin, string tool, string text);

    [LoggerMessage(Level = LogLevel.Information, Message = "Plugin {Plugin}, tool {Tool} ended with {Code}: {Text}")]
    private static partial void LogEnded(ILogger logger, string plugin, string tool, string code, string text);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Plugin {Plugin}, tool {Tool} failed in plugin.js line {Line}: {Text}")]
    private static partial void LogFailed(ILogger logger, string plugin, string tool, string line, string text);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Plugin {Plugin}, tool {Tool} failed in the script host")]
    private static partial void LogHostFailure(ILogger logger, Exception exception, string plugin, string tool);
}
