using System.Text.Json;
using System.Text.Json.Nodes;
using Marshal.Abstractions;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Tools;
using Marshal.Testing;

namespace Marshal.Plugins.Tests.Proxmox;

public sealed class InfraToolsTests : IAsyncLifetime
{
    private FakeProxmox _pve = null!;
    private ProxmoxHarness _infra = null!;

    public async ValueTask InitializeAsync()
    {
        _pve = await FakeProxmox.StartAsync();
        _infra = new ProxmoxHarness(ProxmoxHarness.Section(_pve.Address, FakeProxmox.Fingerprint));
    }

    public async ValueTask DisposeAsync()
    {
        _infra.Dispose();
        await _pve.DisposeAsync();
    }

    [Fact]
    public async Task Tools_SafeTrustedInInfraNamespace()
    {
        IReadOnlyList<ITool> tools = await _infra.ToolsAsync();

        Assert.Equal(["infra.overview", "infra.guests", "infra.storage", "infra.tasks"], tools.Select(tool => tool.Descriptor.Id.ToString()));
        Assert.All(tools, tool => Assert.Equal((RiskTier.Safe, false, false), (tool.Descriptor.DefaultTier, tool.Descriptor.UntrustedOutput, tool.Descriptor.Persists)));
        Assert.All(tools, tool => Assert.Equal(("Ich sehe auf dem Server nach.", "Let me check the server."), (tool.Descriptor.Fillers["de"], tool.Descriptor.Fillers["en"])));
    }

    [Fact]
    public async Task Parameters_AsBefore()
    {
        var schemas = (await _infra.ToolsAsync()).ToDictionary(tool => tool.Descriptor.Id.Name, tool => tool.Descriptor.ParametersSchema.GetProperty("properties"));

        Assert.Equal(["running", "stopped", "paused"], schemas["guests"].GetProperty("status").GetProperty("enum").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal("string", schemas["guests"].GetProperty("node").GetProperty("type").GetString());
        Assert.Equal("boolean", schemas["tasks"].GetProperty("failedOnly").GetProperty("type").GetString());
        Assert.Equal("date-time", schemas["tasks"].GetProperty("since").GetProperty("format").GetString());
        Assert.Empty(schemas["overview"].EnumerateObject());
        Assert.Empty(schemas["storage"].EnumerateObject());
    }

    [Fact]
    public async Task NotConfigured_NoTools()
    {
        using var infra = new ProxmoxHarness([]);

        Assert.Empty(await infra.ToolsAsync());
    }

    [Fact]
    public async Task Requests_OnlyGetWithTheToken()
    {
        await InvokeAsync("overview");
        await InvokeAsync("tasks");

        string authorization = $"PVEAPIToken={FakeProxmox.TokenId}={FakeProxmox.TokenValue}";
        Assert.Equal([("GET", "/api2/json/cluster/resources", authorization), ("GET", "/api2/json/cluster/tasks", authorization)], _pve.Requests);
    }

    [Fact]
    public async Task Overview_NodesGuestCountsAndFullStorages()
    {
        Assert.Equal(
            """{"nodes":[{"name":"pve1","online":true,"cpuPercent":12.5,"memoryPercent":25,"uptimeHours":100},{"name":"pve2","online":false,"cpuPercent":0,"memoryPercent":0,"uptimeHours":0}],"guests":{"running":2,"stopped":1},"fullStorages":[{"name":"local","node":"pve1","percentUsed":90}]}""",
            await TextAsync("overview"));
    }

    [Fact]
    public async Task Guests_FilteredByStatusAndNode_TemplatesExcluded()
    {
        JsonElement running = await InvokeAsync("guests", new { status = "running" });
        JsonElement onPve2 = await InvokeAsync("guests", new { node = "PVE2" });
        JsonElement all = await InvokeAsync("guests");

        Assert.Equal(["nas", "pihole"], running.EnumerateArray().Select(guest => guest.GetProperty("name").GetString()));
        Assert.Equal(("vm", "container"), (running[0].GetProperty("type").GetString(), running[1].GetProperty("type").GetString()));
        Assert.Equal("""{"id":100,"name":"nas","type":"vm","node":"pve1","status":"running","cpuPercent":50,"memoryGb":4,"maxMemoryGb":8,"uptimeHours":2}""", running[0].GetRawText());
        Assert.Equal("win11", Assert.Single(onPve2.EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal(3, all.GetArrayLength());
    }

    [Fact]
    public async Task Guests_UnknownStatus_Invalid()
    {
        Result<ToolOutput> result = await _infra.CallAsync("guests", new { status = "zombie" });

        Assert.Equal(("infra.invalid_arguments", "Unknown status 'zombie'; use running, stopped or paused."), (result.Error.Code, result.Error.Message));
    }

    [Fact]
    public async Task Storage_SharedStorageOnce()
    {
        JsonElement storage = await InvokeAsync("storage");

        Assert.Equal(2, storage.GetArrayLength());
        JsonElement nfs = storage.EnumerateArray().Single(entry => entry.GetProperty("name").GetString() == "nfs-backup");
        Assert.Equal("""{"name":"nfs-backup","node":null,"type":"nfs","shared":true,"usedGb":465.7,"totalGb":1862.6,"percentUsed":25}""", nfs.GetRawText());
    }

    [Fact]
    public async Task Tasks_NewestFirst_FailedOnlyAndSince()
    {
        JsonElement all = await InvokeAsync("tasks");
        JsonElement failed = await InvokeAsync("tasks", new { failedOnly = true });

        Assert.Equal(["vzdump", "qmstart", "vzdump"], all.EnumerateArray().Select(task => task.GetProperty("type").GetString()));
        Assert.Equal("running", all[0].GetProperty("status").GetString());
        JsonElement backup = Assert.Single(failed.EnumerateArray());
        Assert.Equal(("vzdump", "job errors", "pve1"), (backup.GetProperty("type").GetString(), backup.GetProperty("status").GetString(), backup.GetProperty("node").GetString()));
    }

    [Fact]
    public async Task Tasks_TimesInIsoWithOffset()
    {
        JsonElement all = await InvokeAsync("tasks");

        Assert.Equal("""{"type":"vzdump","guestId":"101","node":"pve1","user":"root@pam","start":"2025-10-09T14:26:40.0000000+00:00","end":null,"status":"running"}""", Unescaped(all[0]));
        Assert.Equal("""{"type":"vzdump","guestId":null,"node":"pve1","user":"root@pam","start":"2025-10-09T08:53:20.0000000+00:00","end":"2025-10-09T09:53:20.0000000+00:00","status":"job errors"}""", Unescaped(all[2]));
    }

    // The middle task started at 11:40:00 UTC.
    [Theory]
    [InlineData("2025-10-09T11:39:59.0000000+00:00", 2)]
    [InlineData("2025-10-09T11:39:59Z", 2)]
    [InlineData("2025-10-09T11:39:59", 2)]
    [InlineData("2025-10-09 11:39", 2)]
    [InlineData("2025-10-09T11:40:00Z", 1)]
    [InlineData("2025-10-09T13:39:59+02:00", 2)]
    [InlineData("2025-10-09", 3)]
    [InlineData("2025-10-10", 0)]
    public async Task Tasks_Since_TimesWithoutOffsetAreUtc(string since, int expected)
    {
        Assert.Equal(expected, (await InvokeAsync("tasks", new { since })).GetArrayLength());
    }

    [Fact]
    public async Task Tasks_SinceNoTime_Invalid()
    {
        Result<ToolOutput> result = await _infra.CallAsync("tasks", new { since = "yesterday" });

        Assert.Equal(("infra.invalid_arguments", "since 'yesterday' is not an ISO 8601 time."), (result.Error.Code, result.Error.Message));
    }

    [Fact]
    public async Task Tasks_LimitedToFifty()
    {
        _pve.Tasks = [.. Enumerable.Range(0, 60).Select(i => (JsonNode)new JsonObject
        {
            ["upid"] = $"UPID:{i}", ["type"] = "qmstart", ["id"] = "100", ["node"] = "pve1", ["user"] = "root@pam", ["starttime"] = 1760000000 + i, ["endtime"] = 1760000001 + i, ["status"] = "OK",
        })];

        Assert.Equal(50, (await InvokeAsync("tasks")).GetArrayLength());
    }

    [Fact]
    public async Task Run_StaysUntainted()
    {
        MarshalExecutionContext context = TestExecutionContext.Text();

        Assert.True((await _infra.CallAsync("overview", context: context)).IsSuccess);

        Assert.False(context.Taint.IsTainted);
    }

    [Fact]
    public async Task WrongToken_SaysThatTheTokenWasRejected()
    {
        using var infra = new ProxmoxHarness(ProxmoxHarness.Section(_pve.Address, FakeProxmox.Fingerprint), ProxmoxHarness.Secrets("wrong"));

        Error error = (await infra.CallAsync("overview")).Error;

        Assert.Equal(("infra.unavailable", "Proxmox rejected the API token (401); check the token and its PVEAuditor role."), (error.Code, error.Message));
    }

    [Theory]
    [InlineData("overview", 403, "Proxmox rejected the API token (403); check the token and its PVEAuditor role.")]
    [InlineData("tasks", 404, "Proxmox answered 404 for cluster/tasks.")]
    public async Task ErrorStatus_Unavailable(string tool, int status, string message)
    {
        _pve.Status = status;

        Error error = (await _infra.CallAsync(tool)).Error;

        Assert.Equal(("infra.unavailable", message), (error.Code, error.Message));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"data":{}}""")]
    public async Task UnexpectedAnswer_Unavailable(string body)
    {
        _pve.Body = body;

        Error error = (await _infra.CallAsync("storage")).Error;

        Assert.Equal(("infra.unavailable", "Proxmox sent an unexpected answer for cluster/resources."), (error.Code, error.Message));
    }

    [Fact]
    public async Task MissingSecret_UnavailableNamingTheSecret()
    {
        using var infra = new ProxmoxHarness(ProxmoxHarness.Section(_pve.Address, FakeProxmox.Fingerprint), ProxmoxHarness.Secrets(null));

        Error error = (await infra.CallAsync("overview")).Error;

        Assert.Equal("infra.unavailable", error.Code);
        Assert.Contains("proxmox_token", error.Message, StringComparison.Ordinal);
        Assert.Empty(_pve.Requests);
    }

    [Fact]
    public async Task Unreachable_Unavailable()
    {
        await _pve.DisposeAsync();

        Assert.Equal("infra.unavailable", (await _infra.CallAsync("overview")).Error.Code);
    }

    [Fact]
    public async Task PinnedFingerprint_AcceptsOnlyThatCertificate()
    {
        string colons = string.Join(':', FakeProxmox.Fingerprint.ToLowerInvariant().Chunk(2).Select(pair => new string(pair)));
        using var pinned = new ProxmoxHarness(ProxmoxHarness.Section(_pve.Address, colons));
        using var mismatch = new ProxmoxHarness(ProxmoxHarness.Section(_pve.Address, new string('0', 64)));
        using var unpinned = new ProxmoxHarness(ProxmoxHarness.Section(_pve.Address, null));

        Assert.True((await pinned.CallAsync("overview")).IsSuccess);
        Assert.Equal(("infra.unavailable", "infra.unavailable"), ((await mismatch.CallAsync("overview")).Error.Code, (await unpinned.CallAsync("overview")).Error.Code));
        Assert.Single(_pve.Requests);
    }

    // JSON may write + as an escape.
    private static string Unescaped(JsonElement value) => value.GetRawText().Replace("\\u002B", "+", StringComparison.Ordinal);

    private async Task<string> TextAsync(string name, object? arguments = null)
    {
        Result<ToolOutput> result = await _infra.CallAsync(name, arguments);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
        return result.Value.Content;
    }

    private async Task<JsonElement> InvokeAsync(string name, object? arguments = null) => JsonDocument.Parse(await TextAsync(name, arguments)).RootElement.Clone();
}
