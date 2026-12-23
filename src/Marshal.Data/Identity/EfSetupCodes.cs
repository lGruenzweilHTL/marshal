using Marshal.Abstractions.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Marshal.Data.Identity;

/// <summary>
/// Setup codes stored as a hash on the instance owner. The owner counts as claimed once it has a password, an
/// external login or a passkey (the same rule the login providers use).
/// </summary>
public sealed class EfSetupCodes(IDbContextFactory<MarshalDbContext> contexts, IInstanceOwner instanceOwner) : ISetupCodes
{
    public async Task<bool> IsPendingAsync(CancellationToken cancellationToken)
    {
        OwnerId id = await instanceOwner.GetAsync(cancellationToken);
        await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
        return !await IsClaimedAsync(db, await db.Users.SingleAsync(user => user.Id == id, cancellationToken), cancellationToken);
    }

    public async Task<string?> IssueAsync(CancellationToken cancellationToken)
    {
        OwnerId id = await instanceOwner.GetAsync(cancellationToken);
        await using MarshalDbContext db = await contexts.CreateDbContextAsync(cancellationToken);
        User owner = await db.Users.SingleAsync(user => user.Id == id, cancellationToken);
        if (await IsClaimedAsync(db, owner, cancellationToken))
        {
            if (owner.SetupCodeHash is not null)
            {
                owner.SetupCodeHash = null;
                await db.SaveChangesAsync(cancellationToken);
            }

            return null;
        }

        string code = SetupCode.Generate();
        owner.SetupCodeHash = SetupCode.Hash(code);
        await db.SaveChangesAsync(cancellationToken);
        return code;
    }

    private static async Task<bool> IsClaimedAsync(MarshalDbContext db, User owner, CancellationToken cancellationToken) =>
        owner.PasswordHash is not null
        || await db.Set<IdentityUserLogin<OwnerId>>().AnyAsync(login => login.UserId == owner.Id, cancellationToken)
        || await db.Set<IdentityUserPasskey<OwnerId>>().AnyAsync(passkey => passkey.UserId == owner.Id, cancellationToken);
}
