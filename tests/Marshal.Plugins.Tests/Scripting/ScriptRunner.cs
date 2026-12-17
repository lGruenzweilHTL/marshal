using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Tools;
using Marshal.Plugins.Bundles;
using Marshal.Plugins.Http;
using Marshal.Plugins.Scripting;
using Marshal.Testing;

namespace Marshal.Plugins.Tests.Scripting;

/// <summary>Runs the body of a tool function in the real script host.</summary>
internal sealed class ScriptRunner
{
    public PluginLimits Limits { get; init; } = PluginLimits.Default;

    public FakePluginHttp Http { get; } = new();

    /// <summary>Used instead of <see cref="Http"/> when set.</summary>
    public IPluginHttp? RealHttp { get; init; }

    public ListLogger<JintScriptHost> Log { get; } = new();

    public bool TrustedOutput { get; init; } = true;

    public Dictionary<string, JsonElement> Settings { get; init; } = [];

    private JintScriptHost? _host;

    public JintScriptHost Host => _host ??= new JintScriptHost(Limits, TimeProvider.System, Log);

    /// <summary>Runs <paramref name="body"/> as <c>export function run(args, marshal) { ... }</c>.</summary>
    public Task<Result<string>> RunAsync(string body, object? arguments = null, CancellationToken? cancellationToken = null) =>
        RunSourceAsync($"export function run(args, marshal) {{ {body} }}", arguments, cancellationToken);

    public Task<Result<string>> RunSourceAsync(string source, object? arguments = null, CancellationToken? cancellationToken = null)
    {
        PluginScriptParse parsed = Host.Parse(source, ["run"]);
        Assert.Empty(parsed.Problems);
        return RunAsync(parsed.Script!, arguments, cancellationToken);
    }

    public Task<Result<string>> RunAsync(PluginScript script, object? arguments = null, CancellationToken? cancellationToken = null) =>
        Host.RunAsync(script, Call(arguments), cancellationToken ?? TestContext.Current.CancellationToken);

    private PluginScriptCall Call(object? arguments) => new(
        "sunshade",
        "shades",
        new PluginToolManifest("run", "Runs.", JsonSerializer.SerializeToElement(new { type = "object" }), RiskTier.Safe, TrustedOutput, ["GET"], false, new Dictionary<string, string>()),
        JsonSerializer.SerializeToElement(arguments ?? new { }),
        Settings,
        "de",
        "Europe/Vienna",
        RealHttp ?? Http);
}

/// <summary>Answers every request from a function and records it.</summary>
internal sealed class FakePluginHttp : IPluginHttp
{
    public List<PluginHttpRequest> Requests { get; } = [];

    public Func<PluginHttpRequest, CancellationToken, Task<Result<PluginHttpResponse>>> Answer { get; set; } =
        (_, _) => Task.FromResult<Result<PluginHttpResponse>>(new PluginHttpResponse(200, "application/json", "{\"ok\":true}"u8.ToArray()));

    public Task<Result<PluginHttpResponse>> SendAsync(PluginHttpRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Answer(request, cancellationToken);
    }
}
