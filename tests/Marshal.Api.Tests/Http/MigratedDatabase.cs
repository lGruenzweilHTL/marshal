using Marshal.Data;
using Marshal.Data.Persistence;
using Marshal.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace Marshal.Api.Tests.Http;

/// <summary>
/// An empty, fully migrated database, created once per test process. Hosts start from a copy of it instead of
/// applying every migration again.
/// </summary>
internal static class MigratedDatabase
{
    private static readonly Lazy<Task<byte[]>> _content = new(CreateAsync);

    /// <summary>Writes the copy before the host's own startup work, which is registered after it.</summary>
    public sealed class CopyOnStart(string path) : IHostedLifecycleService
    {
        public async Task StartingAsync(CancellationToken cancellationToken)
        {
            // A test that prepared its own database keeps it.
            if (File.Exists(path))
                return;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, await _content.Value, cancellationToken);
        }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private static async Task<byte[]> CreateAsync()
    {
        string directory = Directory.CreateTempSubdirectory("marshal-template-").FullName;
        try
        {
            string path = Path.Combine(directory, "marshal.db");
            DbContextOptions<MarshalDbContext> options = new DbContextOptionsBuilder<MarshalDbContext>().UseMarshalSqlite($"Data Source={path};Pooling=False").Options;
            await using (var db = new MarshalDbContext(options, new FakeExecutionContextAccessor()))
            {
                await db.Database.MigrateAsync();
                // Committed pages can still be in the write-ahead log; the file alone must be complete.
                await db.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE)");
            }

            return await File.ReadAllBytesAsync(path);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
