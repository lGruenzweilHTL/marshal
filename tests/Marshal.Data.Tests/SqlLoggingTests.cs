using Marshal.Data.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Marshal.Data.Tests;

public sealed class SqlLoggingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Statements_AreLoggedAtDebugOnly()
    {
        var entries = new List<(LogLevel Level, string Category)>();
        using ILoggerFactory loggers = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(new Capture(entries)));
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Ct);
        DbContextOptions<MarshalDbContext> options = new DbContextOptionsBuilder<MarshalDbContext>().UseMarshalSqlite(connection).UseLoggerFactory(loggers).Options;
        await using var context = new MarshalDbContext(options, new Marshal.Testing.FakeExecutionContextAccessor());

        await context.Database.ExecuteSqlRawAsync("SELECT 1", Ct);

        List<(LogLevel Level, string Category)> sql = [.. entries.Where(entry => entry.Category == "Microsoft.EntityFrameworkCore.Database.Command")];
        Assert.NotEmpty(sql);
        Assert.All(sql, entry => Assert.True(entry.Level <= LogLevel.Debug, $"{entry.Level} statement log"));
    }

    private sealed class Capture(List<(LogLevel, string)> entries) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CategoryLogger(categoryName, entries);

        public void Dispose()
        {
        }
    }

    private sealed class CategoryLogger(string category, List<(LogLevel, string)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            entries.Add((logLevel, category));
    }
}
