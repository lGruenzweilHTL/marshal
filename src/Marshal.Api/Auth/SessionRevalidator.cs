using System.Collections.Concurrent;
using System.Security.Claims;
using Marshal.Data.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Marshal.Api.Auth;

/// <summary>
/// Re-checks a session cookie's user against the user store (still there, same roles) at most every
/// <see cref="Interval"/>, so demoting or deleting a user ends their running sessions. A session that no longer matches
/// is rejected and its ticket removed; the user signs in again. The password lockout does not end sessions: anyone who
/// knows a user name could trigger it.
/// </summary>
internal sealed class SessionRevalidator(TimeProvider time)
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private const int PruneAbove = 1000;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _checked = new(StringComparer.Ordinal);

    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        ClaimsPrincipal principal = context.Principal!;
        string[] roles = [.. principal.FindAll(ClaimTypes.Role).Select(claim => claim.Value).Order(StringComparer.Ordinal)];
        string? owner = principal.FindFirstValue(MarshalClaims.Owner);
        // The key includes the roles, so a session whose claims differ from the user's other sessions is checked itself.
        string key = $"{owner}|{string.Join(',', roles)}";
        DateTimeOffset now = time.GetUtcNow();
        if (owner is not null && _checked.TryGetValue(key, out DateTimeOffset last) && now - last < Interval)
            return;

        UserManager<User> users = context.HttpContext.RequestServices.GetRequiredService<UserManager<User>>();
        User? user = owner is null ? null : await users.FindByIdAsync(owner);
        if (user is null || !roles.SequenceEqual((await users.GetRolesAsync(user)).Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            _checked.TryRemove(key, out _);
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(MarshalAuthSchemes.Cookie);
            return;
        }

        if (_checked.Count > PruneAbove)
        {
            foreach ((string stale, _) in _checked.Where(entry => now - entry.Value >= Interval))
                _checked.TryRemove(stale, out _);
        }

        _checked[key] = now;
    }
}
