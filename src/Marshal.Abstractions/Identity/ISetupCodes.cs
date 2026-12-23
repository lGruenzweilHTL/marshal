namespace Marshal.Abstractions.Identity;

/// <summary>
/// The one-time code that lets someone claim the instance owner with local credentials. Only a hash is stored.
/// </summary>
public interface ISetupCodes
{
    /// <summary>
    /// Creates a new code for the unclaimed instance owner and returns it; a code from before stops working. Returns
    /// null (and stores nothing) when the owner is already claimed.
    /// </summary>
    Task<string?> IssueAsync(CancellationToken cancellationToken);

    /// <summary>True while the instance owner is unclaimed, so a setup code is needed.</summary>
    Task<bool> IsPendingAsync(CancellationToken cancellationToken);
}
