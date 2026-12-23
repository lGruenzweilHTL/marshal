using System.Collections;
using Marshal.Abstractions.Audit;
using Marshal.Abstractions.Execution;
using Marshal.Abstractions.Identity;
using Marshal.Abstractions.Tasks;
using Marshal.Abstractions.Tokens;
using Marshal.Api.Cli.Checks;
using Marshal.Api.Cli.Setup;
using Marshal.Api.Configuration;
using Marshal.Api.Hosting;
using Marshal.Core.Configuration;
using Marshal.Core.Configuration.Migrations;
using Marshal.Core.Execution;
using Marshal.Core.Secrets;
using Marshal.Core.Identity;
using Marshal.Data;
using Marshal.Data.Persistence;
using Marshal.Demo;
using Marshal.Demo.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Cli;

/// <summary>
/// Command mode of the container entry point (<c>marshal tokens ...</c>, <c>marshal setup-code</c>, <c>marshal check</c>, <c>marshal demo ...</c>, <c>marshal plugins ...</c>, <c>marshal init ...</c>, <c>marshal backup</c>, <c>marshal tls export</c>, <c>marshal migrate-config ...</c>); runs before and instead of the web host.
/// </summary>
internal static class MarshalCli
{
    public static bool IsCommand(string[] args) => args is ["tokens", ..] or ["demo", ..] or ["plugins", ..] or ["init", ..] or ["backup", ..] or ["migrate-config", ..] or ["setup-code", ..] or ["tls", ..] or ["check", ..];

    public static async Task<int> RunAsync(string[] args, IDictionary environment)
    {
        if (args is ["plugins", ..])
            return await new PluginsCommand(Console.Out, Console.Error).RunAsync(args[1..], CancellationToken.None);
        if (args is ["init", ..])
        {
            if (OperatingSystem.IsWindows())
            {
                await Console.Error.WriteLineAsync("marshal init writes Unix file modes and runs in the Linux image.");
                return 1;
            }

            return new InitCommand(new SystemTerminal(environment), Console.In, InitEnvironment.Current()).Run(args[1..]);
        }

        if (args is ["tls", ..])
            return RunTls(args[1..], environment);
        if (args is ["migrate-config", ..])
            return await RunMigrateConfigAsync(args[1..]);
        if (args is ["backup", ..])
            return await RunBackupAsync(args[1..], environment);
        if (args is ["check", ..])
            return await RunCheckAsync(environment);
        if (args is ["demo", ..])
            return await RunDemoAsync(args, environment);

        HostApplicationBuilder builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddMarshalConfiguration(environment[MarshalApp.ConfigDirectoryVariable] as string ?? "/config", environment);
        builder.Services.AddLogging();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IExecutionContextAccessor, AsyncLocalExecutionContextAccessor>();
        builder.Services.AddOptions<PathsOptions>().Bind(builder.Configuration.GetSection("paths"));
        builder.Services.AddOptions<OwnerOptions>().Bind(builder.Configuration.GetSection("owner"));
        builder.Services.AddOptions<InstanceOptions>().Bind(builder.Configuration.GetSection("instance"));
        builder.Services.AddSingleton<IInstanceTimeZone, ConfiguredInstanceTimeZone>();
        builder.Services.AddMarshalData(builder.Configuration, MarshalApp.ConnectionString);

        using IHost host = builder.Build();
        IServiceProvider services = host.Services;
        OwnerOptions owner = services.GetRequiredService<IOptions<OwnerOptions>>().Value;
        Directory.CreateDirectory(services.GetRequiredService<IOptions<PathsOptions>>().Value.Data);
        await using (MarshalDbContext db = await services.GetRequiredService<IDbContextFactory<MarshalDbContext>>().CreateDbContextAsync())
        {
            await new DatabaseInitializer(db, TimeProvider.System, services.GetRequiredService<ILogger<DatabaseInitializer>>())
                .InitializeAsync(new InstanceOwnerSeed(owner.DisplayName, owner.Language, await services.GetRequiredService<IInstanceTimeZone>().GetAsync(CancellationToken.None)), CancellationToken.None);
        }

        if (args is ["setup-code", ..])
            return await new SetupCodeCommand(services.GetRequiredService<ISetupCodes>(), Console.Out, Console.Error).RunAsync(args[1..], CancellationToken.None);

        var command = new TokenCommand(
            services.GetRequiredService<IApiTokenService>(),
            services.GetRequiredService<IAuditLog>(),
            services.GetRequiredService<IInstanceOwner>(),
            services.GetRequiredService<IExecutionContextAccessor>(),
            TimeProvider.System,
            Console.Out,
            Console.Error);
        return await command.RunAsync(args[1..], CancellationToken.None);
    }

    /// <summary><c>marshal tls export</c> reads a file in the data folder; no host, no database.</summary>
    private static int RunTls(string[] args, IDictionary environment)
    {
        IConfigurationRoot configuration = new ConfigurationBuilder().AddMarshalConfiguration(environment[MarshalApp.ConfigDirectoryVariable] as string ?? "/config", environment).Build();
        return new TlsCommand(configuration["paths:data"] ?? new PathsOptions().Data, Console.Out, Console.Error).Run(args);
    }

    /// <summary>
    /// <c>marshal migrate-config</c> works on files only: no host, no database. The secrets folder is the config directory's sibling
    /// (the install folder layout) and is only read for the secret names.
    /// </summary>
    private static async Task<int> RunMigrateConfigAsync(string[] args)
    {
        string? directory = args.SkipWhile(argument => argument != "--dir").Skip(1).FirstOrDefault();
        string secrets = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(directory ?? "."))!, "secrets");
        var command = new MigrateConfigCommand(
            ConfigMigrations.All,
            new ConfigCandidateValidator(secrets),
            InitEnvironment.Current().Version,
            SystemOwnership.TryChown,
            Console.Out,
            Console.Error);
        return await command.RunAsync(args, CancellationToken.None);
    }

    /// <summary>
    /// <c>marshal backup</c> builds the web host's services (without starting the host) for the same backup job the nightly
    /// task runs; it does not initialize or migrate the database, so it is safe next to the running instance.
    /// </summary>
    private static async Task<int> RunBackupAsync(string[] args, IDictionary environment)
    {
        // The command prints the folder as its last line; the host's information logs (every SQL command) would bury it.
        var quiet = new Hashtable();
        foreach (DictionaryEntry entry in environment)
            quiet[entry.Key] = entry.Value;
        quiet["MARSHAL__Logging__LogLevel__Default"] = "Warning";
        await using WebApplication app = MarshalApp.Create([], quiet);
        var command = new BackupCommand(app.Services.GetRequiredService<IManualBackup>(), Console.Out, Console.Error);
        return await command.RunAsync(args, CancellationToken.None);
    }

    /// <summary>
    /// <c>marshal check</c> builds the web host's services (without starting the host, binding a port or touching the
    /// database) and calls every configured service once. Secrets resolve as at startup; a required one that is missing
    /// is a failed check of its own.
    /// </summary>
    private static async Task<int> RunCheckAsync(IDictionary environment)
    {
        var quiet = new Hashtable();
        foreach (DictionaryEntry entry in environment)
            quiet[entry.Key] = entry.Value;
        quiet["MARSHAL__Logging__LogLevel__Default"] = "Warning";
        await using WebApplication app = MarshalApp.Create([], quiet);
        IServiceProvider services = app.Services;

        var missing = new List<string>();
        SecretBinder secrets = services.GetRequiredService<SecretBinder>();
        foreach ((object options, string path) in SecretBoundOptions.All(services))
            missing.AddRange((await secrets.BindAsync(options, path, CancellationToken.None)).MissingRequired);

        IEnumerable<IInstanceCheckSource> sources = [new MissingSecretsSource(missing), .. services.GetServices<IInstanceCheckSource>()];
        return await new CheckCommand(sources, Console.Out, TimeSpan.FromMinutes(2)).RunAsync(CancellationToken.None);
    }

    /// <summary>
    /// <c>marshal demo ...</c> needs the memory store and its embedding model, so it builds the web host's services
    /// (without starting the host) and initializes the database the way startup does.
    /// </summary>
    private static async Task<int> RunDemoAsync(string[] args, IDictionary environment)
    {
        await using WebApplication app = MarshalApp.Create([], environment);
        IServiceProvider services = app.Services;
        OwnerOptions owner = services.GetRequiredService<IOptions<OwnerOptions>>().Value;
        Directory.CreateDirectory(services.GetRequiredService<IOptions<PathsOptions>>().Value.Data);
        await using (MarshalDbContext db = await services.GetRequiredService<IDbContextFactory<MarshalDbContext>>().CreateDbContextAsync())
        {
            await new DatabaseInitializer(db, TimeProvider.System, services.GetRequiredService<ILogger<DatabaseInitializer>>())
                .InitializeAsync(new InstanceOwnerSeed(owner.DisplayName, owner.Language, await services.GetRequiredService<IInstanceTimeZone>().GetAsync(CancellationToken.None)), CancellationToken.None);
        }

        // The embedding provider may need its API key; secrets resolve as at startup (missing ones surface on use).
        SecretBinder secrets = services.GetRequiredService<SecretBinder>();
        foreach ((object options, string path) in SecretBoundOptions.All(services))
            await secrets.BindAsync(options, path, CancellationToken.None);

        var command = new DemoCommand(
            services.GetRequiredService<IDemoSeeder>(),
            services.GetRequiredService<IDemoReset>(),
            services.GetRequiredService<IInstanceOwner>(),
            services.GetRequiredService<IOptions<DemoOptions>>().Value.Enabled,
            Console.Out,
            Console.Error);
        return await command.RunAsync(args[1..], CancellationToken.None);
    }
}
