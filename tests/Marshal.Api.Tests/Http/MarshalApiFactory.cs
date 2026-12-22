using System.Net.Http.Headers;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Tokens;
using Marshal.Abstractions.Tools;
using Marshal.Core.Models;
using Marshal.Data;
using Marshal.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Marshal.Api.Tests.Http;

/// <summary>
/// The real host in-process, with temp volumes and a scripted fake model for every configured model.
/// </summary>
public sealed class MarshalApiFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings;

    public MarshalApiFactory(Dictionary<string, string?>? settings = null, params ITool[] tools)
    {
        Root = Directory.CreateTempSubdirectory("marshal-api-").FullName;
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(SecretsDirectory);
        Directory.CreateDirectory(WebRoot);
        _settings = new Dictionary<string, string?>
        {
            ["paths:config"] = ConfigDirectory,
            ["paths:data"] = Path.Combine(Root, "data"),
            ["paths:secrets"] = SecretsDirectory,
            ["models:fast:tier"] = "fast",
            ["models:fast:provider"] = "ollama",
            ["models:fast:model"] = "qwen3",
            ["models:standard:tier"] = "standard",
            ["models:standard:provider"] = "ollama",
            ["models:standard:model"] = "qwen3",
            ["embedding:provider"] = "ollama",
            ["embedding:model"] = "bge-m3",
            ["owner:displayName"] = "Lukas",
            ["owner:language"] = "en",
            ["instance:timeZone"] = "Europe/Vienna",
            // Most tests assert on the full tool list; tool retrieval tests turn it back on.
            ["tools:retrieval:enabled"] = "false",
            // A trusted proxy that no test sends from, so the "forwarded headers are unconfigured" warning stays quiet.
            ["http:trustedProxies:0"] = "192.0.2.1",
            // Tests sign in many users from one address; rate limit tests lower this.
            ["auth:loginAttemptsPerMinute"] = "1000",
        };
        foreach ((string key, string? value) in settings ?? [])
            _settings[key] = value;

        Tools = tools;
    }

    /// <summary>The peer address every request appears to come from (the in-memory server has none); loopback by default.</summary>
    public System.Net.IPAddress? RemoteIp { get; init; } = System.Net.IPAddress.Loopback;

    /// <summary>The host's configuration values; change them before the first request starts the host.</summary>
    public IDictionary<string, string?> Settings => _settings;

    public string Root { get; }

    public string ConfigDirectory => Path.Combine(Root, "config");

    public string SecretsDirectory => Path.Combine(Root, "secrets");

    /// <summary>The host's web root (the built SPA in production); empty unless a test writes files into it.</summary>
    public string WebRoot => Path.Combine(Root, "wwwroot");

    public FakeChatClient Model { get; } = new();

    public FakeEmbeddingGenerator Embeddings { get; } = new();

    /// <summary>What the model providers answer to the health probe, by model name; everything else is available.</summary>
    public Dictionary<string, ModelAvailability> ModelCatalog { get; } = [];

    public IReadOnlyList<ITool> Tools { get; }

    /// <summary>Extra service registrations applied after the host's own (e.g. a fake IdP backchannel).</summary>
    public Action<IServiceCollection>? TestServices { get; set; }

    /// <summary>Start on an empty database and apply every migration, instead of starting from a migrated copy.</summary>
    public bool EmptyDatabase { get; init; }

    /// <summary>Creates a token for the instance owner and returns a client that sends it.</summary>
    public async Task<HttpClient> ClientWithTokenAsync(params string[] scopes)
    {
        string token = await CreateTokenAsync(scopes);
        HttpClient client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task<string> CreateTokenAsync(params string[] scopes)
    {
        using IServiceScope scope = Services.CreateScope();
        OwnerId owner = await scope.ServiceProvider.GetRequiredService<IInstanceOwner>().GetAsync(CancellationToken.None);
        using (scope.ServiceProvider.GetRequiredService<IExecutionContextAccessor>().Use(new MarshalExecutionContext { OwnerId = owner, Source = SessionSource.Api }))
            return (await scope.ServiceProvider.GetRequiredService<IApiTokenService>().CreateAsync("test", scopes, null, CancellationToken.None)).Value.Plaintext;
    }

    /// <summary>Runs <paramref name="work"/> on a database context scoped to <paramref name="owner"/>.</summary>
    public async Task<T> WithDatabaseAsync<T>(OwnerId owner, Func<MarshalDbContext, Task<T>> work)
    {
        _ = Server;
        using IDisposable scope = Services.GetRequiredService<IExecutionContextAccessor>().Use(new MarshalExecutionContext { OwnerId = owner, Source = SessionSource.Web });
        await using MarshalDbContext db = await Services.GetRequiredService<IDbContextFactory<MarshalDbContext>>().CreateDbContextAsync();
        return await work(db);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseWebRoot(WebRoot);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(_settings));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IChatClientFactory>();
            services.AddSingleton<IChatClientFactory>(new FakeFactory(Model));
            services.RemoveAll<IModelCatalogProbe>();
            services.AddSingleton<IModelCatalogProbe>(new FakeCatalogProbe(ModelCatalog));
            services.RemoveAll<IEmbeddingGeneratorFactory>();
            services.AddSingleton<IEmbeddingGeneratorFactory>(new FakeEmbeddingFactory(Embeddings));
            foreach (ITool tool in Tools)
                services.AddSingleton(tool);

            services.AddSingleton<IStartupFilter>(new RemoteAddressFilter(RemoteIp));
            TestServices?.Invoke(services);

            // First, so the copy is there before the startup work opens the database. Not earlier: a failed
            // configuration stage must leave no database behind.
            if (!EmptyDatabase)
                services.Insert(0, ServiceDescriptor.Singleton<IHostedService>(new MigratedDatabase.CopyOnStart(Path.Combine(_settings["paths:data"]!, "marshal.db"))));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        if (disposing && Directory.Exists(Root))
            Directory.Delete(Root, recursive: true);
    }

    private sealed class RemoteAddressFilter(System.Net.IPAddress? address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, pipeline) =>
            {
                context.Connection.RemoteIpAddress ??= address;
                return pipeline(context);
            });
            next(app);
        };
    }

    private sealed class FakeFactory(IChatClient client) : IChatClientFactory
    {
        public IChatClient Create(string key, ModelOptions options) => client;
    }

    private sealed class FakeCatalogProbe(Dictionary<string, ModelAvailability> answers) : IModelCatalogProbe
    {
        public Task<ModelAvailability> ProbeAsync(ModelEndpoint target, CancellationToken cancellationToken) =>
            Task.FromResult(answers.GetValueOrDefault(target.Model, ModelAvailability.Available));
    }

    private sealed class FakeEmbeddingFactory(IEmbeddingGenerator<string, Embedding<float>> generator) : IEmbeddingGeneratorFactory
    {
        public IEmbeddingGenerator<string, Embedding<float>> Create(EmbeddingModelOptions options) => generator;
    }
}
