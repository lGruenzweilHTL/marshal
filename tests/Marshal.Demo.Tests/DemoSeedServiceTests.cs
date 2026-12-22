using Marshal.Abstractions;
using Marshal.Abstractions.Identity;
using Marshal.Demo.Seeding;
using Marshal.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Marshal.Demo.Tests;

public sealed class DemoSeedServiceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 13, 9, 30, 0, TimeSpan.Zero));
    private readonly RecordingSeeder _seeder = new();
    private readonly SettableOwner _owner = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Start_OwnerExists_SeedsOnce()
    {
        _owner.Owner = TestExecutionContext.OwnerA;

        await RunAsync();
        await RunAsync();

        Assert.Equal([TestExecutionContext.OwnerA], _seeder.Seeded);
    }

    [Fact]
    public async Task Start_DemoOff_SeedsNothing()
    {
        _owner.Owner = TestExecutionContext.OwnerA;

        await RunAsync(enabled: false);

        Assert.Empty(_seeder.Seeded);
    }

    [Fact]
    public async Task Start_AfterReset_DoesNotSeedAgain()
    {
        _owner.Owner = TestExecutionContext.OwnerA;
        _seeder.SeededBefore = true;

        await RunAsync();

        Assert.Empty(_seeder.Seeded);
    }

    [Fact]
    public async Task Start_SeedTimesOut_HostKeepsRunning()
    {
        _owner.Owner = TestExecutionContext.OwnerA;
        _seeder.Failure = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.", new TimeoutException());

        DemoSeedService service = Service();
        await service.StartAsync(Ct);
        await service.ExecuteTask!;

        Assert.Equal(TaskStatus.RanToCompletion, service.ExecuteTask!.Status);
    }

    [Fact]
    public async Task Start_MemoriesMissingFromAnEarlierSeed_SeedsThemNow()
    {
        _owner.Owner = TestExecutionContext.OwnerA;
        _seeder.SeededBefore = true;
        _seeder.MemoryMissing = true;

        await RunAsync();

        Assert.Empty(_seeder.Seeded);
        Assert.Equal([TestExecutionContext.OwnerA], _seeder.MemorySeeded);
    }

    [Fact]
    public async Task Start_MemorySeedTimesOutAgain_HostKeepsRunning()
    {
        _owner.Owner = TestExecutionContext.OwnerA;
        _seeder.SeededBefore = true;
        _seeder.MemoryMissing = true;
        _seeder.Failure = new TaskCanceledException("timeout", new TimeoutException());

        DemoSeedService service = Service();
        await service.StartAsync(Ct);
        await service.ExecuteTask!;

        Assert.Equal(TaskStatus.RanToCompletion, service.ExecuteTask!.Status);
    }

    [Fact]
    public async Task Start_HostStopsWhileSeeding_StopsWithoutFault()
    {
        _owner.Owner = TestExecutionContext.OwnerA;
        _seeder.Hang = true;
        DemoSeedService service = Service();
        await service.StartAsync(Ct);
        await WaitForAsync(() => _seeder.Started);

        await service.StopAsync(Ct);

        Assert.True(service.ExecuteTask!.IsCompleted);
    }

    [Fact]
    public async Task OwnerCreatedLater_SeedsWithoutRestart()
    {
        DemoSeedService service = Service();
        await service.StartAsync(Ct);
        await WaitForAsync(() => _owner.Calls > 0);

        _owner.Owner = TestExecutionContext.OwnerA;
        await WaitForAsync(() =>
        {
            // Again each time: the service may start its wait only after the first advance.
            _time.Advance(DemoSeedService.OwnerPoll);
            return _seeder.Seeded.Count > 0;
        });
        await service.StopAsync(Ct);

        Assert.Equal([TestExecutionContext.OwnerA], _seeder.Seeded);
    }

    private async Task RunAsync(bool enabled = true)
    {
        DemoSeedService service = Service(enabled);
        await service.StartAsync(Ct);
        await service.ExecuteTask!;
    }

    private DemoSeedService Service(bool enabled = true) =>
        new(_seeder, _owner, Options.Create(new DemoOptions { Enabled = enabled }), _time, NullLogger<DemoSeedService>.Instance);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 200 && !condition(); attempt++)
            await Task.Delay(10, Ct);
        Assert.True(condition());
    }

    private sealed class RecordingSeeder : IDemoSeeder
    {
        public List<OwnerId> Seeded { get; } = [];

        public bool SeededBefore { get; set; }

        public bool MemoryMissing { get; set; }

        public Exception? Failure { get; set; }

        public bool Hang { get; set; }

        public bool Started { get; private set; }

        public List<OwnerId> MemorySeeded { get; } = [];

        public Task<bool> IsSeededAsync(OwnerId owner, CancellationToken cancellationToken) => Task.FromResult(Seeded.Contains(owner));

        public Task<bool> WasSeededBeforeAsync(OwnerId owner, CancellationToken cancellationToken) => Task.FromResult(SeededBefore || Seeded.Contains(owner));

        public Task<bool> NeedsMemoryAsync(OwnerId owner, CancellationToken cancellationToken) => Task.FromResult(MemoryMissing);

        public async Task<Result<int>> SeedAsync(OwnerId owner, CancellationToken cancellationToken)
        {
            Started = true;
            if (Hang)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            if (Failure is not null)
                throw Failure;

            Seeded.Add(owner);
            return Result.Success(1);
        }

        public Task<Result<int>> SeedMemoryAsync(OwnerId owner, CancellationToken cancellationToken)
        {
            if (Failure is not null)
                throw Failure;

            MemorySeeded.Add(owner);
            MemoryMissing = false;
            return Task.FromResult(Result.Success(1));
        }
    }

    private sealed class SettableOwner : IInstanceOwner
    {
        public OwnerId? Owner { get; set; }

        public int Calls { get; private set; }

        public Task<OwnerId> GetAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Owner is { } owner ? Task.FromResult(owner) : throw new InvalidOperationException("The instance owner has not been created yet.");
        }
    }
}
