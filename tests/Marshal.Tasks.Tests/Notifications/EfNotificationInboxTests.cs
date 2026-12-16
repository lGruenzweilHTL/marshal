using Marshal.Abstractions.Notifications;
using Marshal.Data;
using Marshal.Data.Notifications;
using Marshal.Tasks.Notifications;
using Marshal.Testing;
using Microsoft.Extensions.Time.Testing;
using static Marshal.Testing.TestExecutionContext;

namespace Marshal.Tasks.Tests.Notifications;

public sealed class EfNotificationInboxTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 9, 29, 10, 0, 0, TimeSpan.Zero));
    private TestDatabase _database = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _database = await TestDatabase.CreateAsync();

    public async ValueTask DisposeAsync() => await _database.DisposeAsync();

    [Fact]
    public async Task Count_CountsOnlyUnconsumedInboxedItemsOfTheOwner()
    {
        await AddAsync(OwnerA, NotificationOutcome.Inboxed, consumed: false);
        await AddAsync(OwnerA, NotificationOutcome.Inboxed, consumed: false);
        await AddAsync(OwnerA, NotificationOutcome.Inboxed, consumed: true);
        await AddAsync(OwnerA, NotificationOutcome.Delivered, consumed: false);
        await AddAsync(OwnerB, NotificationOutcome.Inboxed, consumed: false);

        using (_database.Accessor.Use(Text(OwnerA)))
            Assert.Equal(2, await Inbox().CountAsync(Ct));
        using (_database.Accessor.Use(Text(OwnerB)))
            Assert.Equal(1, await Inbox().CountAsync(Ct));
    }

    [Fact]
    public async Task Count_EmptyInbox_IsZero()
    {
        using (_database.Accessor.Use(Text(OwnerA)))
            Assert.Equal(0, await Inbox().CountAsync(Ct));
    }

    private EfNotificationInbox Inbox() => new(_database.Factory, _time);

    private async Task AddAsync(Marshal.Abstractions.Identity.OwnerId owner, NotificationOutcome outcome, bool consumed)
    {
        await using MarshalDbContext db = _database.CreateContext(owner);
        db.Notifications.Add(new Notification
        {
            Id = Guid.CreateVersion7(),
            OwnerId = owner,
            Source = "task:1",
            Priority = NotificationPriority.Low,
            Content = "text",
            Outcome = outcome,
            CreatedAt = _time.GetUtcNow(),
            ConsumedAt = consumed ? _time.GetUtcNow() : null,
        });
        await db.SaveChangesAsync(Ct);
    }
}
