using Marshal.Abstractions.Identity;
using Marshal.Data.Identity;
using Marshal.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Marshal.Data.Tests.Identity;

public sealed class EfSetupCodesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Issue_UnclaimedOwner_ReturnsACodeAndStoresOnlyItsHash()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        EfSetupCodes codes = Codes(database);

        string? code = await codes.IssueAsync(Ct);

        Assert.NotNull(code);
        User owner = await OwnerAsync(database);
        Assert.NotNull(owner.SetupCodeHash);
        Assert.DoesNotContain(code, owner.SetupCodeHash, StringComparison.OrdinalIgnoreCase);
        Assert.True(SetupCode.Verify(code, owner.SetupCodeHash));
    }

    [Fact]
    public async Task Issue_Twice_ReplacesTheOldCode()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        EfSetupCodes codes = Codes(database);
        string first = (await codes.IssueAsync(Ct))!;

        string second = (await codes.IssueAsync(Ct))!;

        Assert.NotEqual(first, second);
        string hash = (await OwnerAsync(database)).SetupCodeHash!;
        Assert.True(SetupCode.Verify(second, hash));
        Assert.False(SetupCode.Verify(first, hash));
    }

    [Fact]
    public async Task Issue_OwnerWithPassword_ReturnsNullAndStoresNothing()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await ChangeOwnerAsync(database, owner => owner.PasswordHash = "hash");

        Assert.Null(await Codes(database).IssueAsync(Ct));

        Assert.Null((await OwnerAsync(database)).SetupCodeHash);
    }

    [Fact]
    public async Task Issue_OwnerWithExternalLogin_ReturnsNull()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using (MarshalDbContext db = database.CreateContext())
        {
            db.UserLogins.Add(new IdentityUserLogin<OwnerId> { LoginProvider = "authentik", ProviderKey = "sub", UserId = (await OwnerAsync(database)).Id });
            await db.SaveChangesAsync(Ct);
        }

        Assert.Null(await Codes(database).IssueAsync(Ct));
    }

    [Fact]
    public async Task Issue_OwnerWithPasskey_ReturnsNull()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        await using (MarshalDbContext db = database.CreateContext())
        {
            db.UserPasskeys.Add(new IdentityUserPasskey<OwnerId>
            {
                CredentialId = [1, 2, 3],
                UserId = (await OwnerAsync(database)).Id,
                Data = new IdentityPasskeyData { PublicKey = [4], Name = "phone", CreatedAt = DateTimeOffset.UnixEpoch, Transports = ["internal"], AttestationObject = [5], ClientDataJson = [6] },
            });
            await db.SaveChangesAsync(Ct);
        }

        Assert.Null(await Codes(database).IssueAsync(Ct));
    }

    [Fact]
    public async Task Issue_AfterTheOwnerWasClaimed_LeavesNoStaleHash()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        EfSetupCodes codes = Codes(database);
        await codes.IssueAsync(Ct);
        await ChangeOwnerAsync(database, owner => owner.PasswordHash = "hash");

        Assert.Null(await codes.IssueAsync(Ct));

        Assert.Null((await OwnerAsync(database)).SetupCodeHash);
    }

    [Fact]
    public async Task IsPending_FollowsTheClaimState()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        EfSetupCodes codes = Codes(database);

        Assert.True(await codes.IsPendingAsync(Ct));

        await ChangeOwnerAsync(database, owner => owner.PasswordHash = "hash");
        Assert.False(await codes.IsPendingAsync(Ct));
    }

    private static EfSetupCodes Codes(TestDatabase database) => new(database.Factory, new EfInstanceOwner(database.Factory));

    private static async Task<User> OwnerAsync(TestDatabase database)
    {
        OwnerId id = await new EfInstanceOwner(database.Factory).GetAsync(Ct);
        await using MarshalDbContext db = database.CreateContext();
        return await db.Users.AsNoTracking().SingleAsync(user => user.Id == id, Ct);
    }

    private static async Task ChangeOwnerAsync(TestDatabase database, Action<User> change)
    {
        OwnerId id = await new EfInstanceOwner(database.Factory).GetAsync(Ct);
        await using MarshalDbContext db = database.CreateContext();
        User owner = await db.Users.SingleAsync(user => user.Id == id, Ct);
        change(owner);
        await db.SaveChangesAsync(Ct);
    }
}
