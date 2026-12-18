using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Marshal.Abstractions.Mcp;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Health;
using Marshal.Core.Mcp;
using Marshal.Core.Secrets;
using Marshal.Data;
using Marshal.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Marshal.Api.Tests.Http;

public sealed class HealthApiTests
{
    [Fact]
    public async Task Health_Anonymous_ReturnsOnlyTheOverallStatus()
    {
        using var factory = new MarshalApiFactory();

        HttpResponseMessage response = await factory.CreateClient().GetAsync("/health", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(["status"], body.EnumerateObject().Select(property => property.Name));
        Assert.Equal("healthy", body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Health_Degraded_Returns200WithoutNamingTheProblem()
    {
        using var factory = new MarshalApiFactory();
        HttpClient client = factory.CreateClient();
        factory.Services.GetRequiredService<SecretHealth>().Set(["printers[0].apiKeySecret (moonraker_voron)"]);

        HttpResponseMessage response = await client.GetAsync("/health", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal("""{"status":"degraded"}""", body);
    }

    [Fact]
    public async Task Health_Unhealthy_Returns503WithoutDescription()
    {
        using var factory = new MarshalApiFactory
        {
            TestServices = services => services.AddHealthChecks().AddCheck("broken", () => HealthCheckResult.Unhealthy("database is locked at /data/marshal.db")),
        };

        HttpResponseMessage response = await factory.CreateClient().GetAsync("/health", Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("""{"status":"unhealthy"}""", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Health_UnknownCoreNamespace_WarnsWithoutFailingStartup()
    {
        using var factory = new MarshalApiFactory(new Dictionary<string, string?> { ["tools:core:0"] = "agent", ["tools:core:1"] = "printr" });

        JsonElement warning = Assert.Single(await WarningsAsync(factory), entry => entry.GetProperty("code").GetString() == "tools.unknown_core_namespace");

        Assert.Equal("tools:printr", warning.GetProperty("component").GetString());
        Assert.Equal("degraded", (await factory.CreateClient().GetFromJsonAsync<JsonElement>("/health", Ct)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task MemoryCheck_WithoutVectorExtension_Unhealthy()
    {
        string path = Path.Combine(Path.GetTempPath(), $"marshal-plain-{Guid.NewGuid():N}.db");
        DbContextOptions<MarshalDbContext> options = new DbContextOptionsBuilder<MarshalDbContext>().UseSqlite($"Data Source={path}").Options;
        var check = new MemoryHealthCheck(new PlainFactory(options));

        HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext(), Ct);

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("sqlite-vec", result.Description, StringComparison.Ordinal);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(path);
    }

    [Fact]
    public async Task Health_McpServerDownAndInvalidFile_WarningsNameThem()
    {
        using var factory = new MarshalApiFactory();
        Directory.CreateDirectory(Path.Combine(factory.ConfigDirectory, "mcp"));
        await File.WriteAllTextAsync(Path.Combine(factory.ConfigDirectory, "mcp", "search.yaml"), "id: search\ntransport: http\nurl: http://127.0.0.1:1/mcp\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(factory.ConfigDirectory, "mcp", "bad.yaml"), "id: home_assistant\ntransport: http\nurl: http://ha/api/mcp\n", Ct);

        JsonElement[] warnings = await WarningsAsync(factory);

        Assert.Contains(warnings, warning => warning.GetProperty("code").GetString() == "mcp.unreachable" && warning.GetProperty("component").GetString() == "mcp:search");
        Assert.Contains(warnings, warning => warning.GetProperty("code").GetString() == "mcp.config_rejected" && warning.GetProperty("component").GetString() == "mcp:bad.yaml");
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/health", Ct)).StatusCode);
    }

    [Fact]
    public async Task Health_UntrustedToolsGlobMatchingNothing_WarningNamesTheGlob()
    {
        await using var server = new FakeMcpServer();
        server.WithTool("todo__get_items");
        using var factory = new MarshalApiFactory();
        factory.TestServices = services => services.AddSingleton<IMcpTransportFactory>(new FakeTransports(server));
        Directory.CreateDirectory(Path.Combine(factory.ConfigDirectory, "mcp"));
        await File.WriteAllTextAsync(Path.Combine(factory.ConfigDirectory, "mcp", "ha.yaml"), "id: ha\ntransport: http\nurl: http://ha/api/mcp\nuntrustedTools: [todo__get_itemz]\n", Ct);

        JsonElement warning = Assert.Single(await WarningsAsync(factory), entry => entry.GetProperty("code").GetString() == "mcp.untrusted_tools_unmatched");

        Assert.Contains("todo__get_itemz", warning.GetProperty("message").GetProperty("en").GetString(), StringComparison.Ordinal);
    }

    private sealed class FakeTransports(FakeMcpServer server) : IMcpTransportFactory
    {
        public ModelContextProtocol.Client.IClientTransport Create(McpConnectionSettings settings) => server.CreateTransport();
    }

    [Fact]
    public async Task Health_MissingOptionalSecret_WarningNamesReferenceNotValue()
    {
        using var factory = new MarshalApiFactory();
        HttpClient client = factory.CreateClient();
        factory.Services.GetRequiredService<SecretHealth>().Set(["printers[0].apiKeySecret (moonraker_voron)"]);

        JsonElement warning = Assert.Single(await WarningsAsync(factory), entry => entry.GetProperty("code").GetString() == "secrets.missing");

        Assert.Contains("printers[0].apiKeySecret (moonraker_voron)", warning.GetProperty("message").GetProperty("en").GetString(), StringComparison.Ordinal);
        Assert.Equal("degraded", (await client.GetFromJsonAsync<JsonElement>("/health", Ct)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Health_FailedConfigReload_Degraded()
    {
        using var factory = new MarshalApiFactory();
        HttpClient client = factory.CreateClient();
        await File.WriteAllTextAsync(Path.Combine(factory.ConfigDirectory, "satellites.yaml"), "satellites: [broken\n", Ct);
        factory.Services.GetRequiredService<Core.Configuration.YamlConfigFile<Core.Satellites.SatellitesFile>>().Reload();

        JsonElement warning = Assert.Single(await WarningsAsync(factory), entry => entry.GetProperty("code").GetString() == "config.reload_failed");

        Assert.Contains("satellites.yaml", warning.GetProperty("message").GetProperty("en").GetString(), StringComparison.Ordinal);
        Assert.Equal("degraded", (await client.GetFromJsonAsync<JsonElement>("/health", Ct)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Health_RejectedSkill_ConfigWarning()
    {
        using var factory = new MarshalApiFactory();
        Directory.CreateDirectory(Path.Combine(factory.ConfigDirectory, "skills", "broken"));
        await File.WriteAllTextAsync(Path.Combine(factory.ConfigDirectory, "skills", "broken", "SKILL.md"), "---\nname: broken\n---\nBody\n", Ct);

        JsonElement warning = Assert.Single(await WarningsAsync(factory), entry => entry.GetProperty("code").GetString() == "config.skill_rejected");

        Assert.Contains("broken/SKILL.md", warning.GetProperty("message").GetProperty("en").GetString(), StringComparison.Ordinal);
    }

    private static async Task<JsonElement[]> WarningsAsync(MarshalApiFactory factory)
    {
        HttpClient admin = await factory.ClientWithTokenAsync(ApiScopes.Admin);
        JsonElement body = await admin.GetFromJsonAsync<JsonElement>("/api/v1/system/health", Ct);
        return [.. body.GetProperty("warnings").EnumerateArray()];
    }

    private sealed class PlainFactory(DbContextOptions<MarshalDbContext> options) : IDbContextFactory<MarshalDbContext>
    {
        public MarshalDbContext CreateDbContext() => new(options, new FakeExecutionContextAccessor());
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
}
