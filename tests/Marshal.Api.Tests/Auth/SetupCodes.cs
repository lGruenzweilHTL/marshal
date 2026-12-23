using Marshal.Abstractions.Identity;
using Marshal.Api.Tests.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Marshal.Api.Tests.Auth;

/// <summary>Creates the setup code the way <c>marshal setup-code</c> does, so tests claim the owner like a user.</summary>
internal static class SetupCodes
{
    /// <summary>A code for the unclaimed owner; a made-up one when the owner is already claimed (the call is then refused anyway).</summary>
    public static async Task<string> IssueAsync(MarshalApiFactory factory)
    {
        _ = factory.Server;
        using IServiceScope scope = factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISetupCodes>().IssueAsync(TestContext.Current.CancellationToken) ?? "ABCDEFGHJK";
    }
}
