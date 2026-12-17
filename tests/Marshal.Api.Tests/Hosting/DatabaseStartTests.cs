using System.Collections.Concurrent;
using Marshal.Api.Tests.Http;
using Marshal.Data.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Marshal.Api.Tests.Hosting;

/// <summary>
/// API test hosts start from a migrated copy; the start that migrates an empty database keeps its own test.
/// </summary>
public sealed class DatabaseStartTests
{
    [Fact]
    public async Task Start_Default_HasNoPendingMigrations()
    {
        var log = new InitializerLog();
        await using var factory = new MarshalApiFactory { TestServices = services => services.AddSingleton<ILoggerProvider>(log) };

        HttpResponseMessage health = await factory.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

        health.EnsureSuccessStatusCode();
        Assert.DoesNotContain(log.Messages, message => message.StartsWith("Applied ", StringComparison.Ordinal));
        Assert.Contains(log.Messages, message => message.StartsWith("Created instance owner ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Start_EmptyDatabase_MigratesAndAnswers()
    {
        var log = new InitializerLog();
        await using var factory = new MarshalApiFactory { EmptyDatabase = true, TestServices = services => services.AddSingleton<ILoggerProvider>(log) };

        HttpResponseMessage health = await factory.CreateClient().GetAsync("/health", TestContext.Current.CancellationToken);

        health.EnsureSuccessStatusCode();
        Assert.Contains(log.Messages, message => message.StartsWith("Applied ", StringComparison.Ordinal));
    }

    /// <summary>Messages of <see cref="DatabaseInitializer"/>.</summary>
    private sealed class InitializerLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Messages { get; } = new();

        public ILogger CreateLogger(string categoryName) =>
            categoryName == typeof(DatabaseInitializer).FullName ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Enqueue(formatter(state, exception));

        public void Dispose()
        {
        }
    }
}
