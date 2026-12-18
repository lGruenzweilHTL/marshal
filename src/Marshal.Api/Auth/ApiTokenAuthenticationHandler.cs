using System.Security.Claims;
using System.Text.Encodings.Web;
using Marshal.Abstractions;
using Marshal.Abstractions.Tokens;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Auth;

/// <summary>
/// <c>Authorization: Bearer &lt;token&gt;</c> for machine clients. The principal carries the token's owner and scopes,
/// so token and cookie principals go through the same scope policies. Executor callback tokens are refused here.
/// </summary>
internal sealed class ApiTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IApiTokenService tokens) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiToken";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = Request.Headers.Authorization;
        if (header is null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        Result<ApiTokenInfo> token = await tokens.ValidateAsync(header["Bearer ".Length..].Trim(), Context.RequestAborted);
        if (token.IsFailure)
            return AuthenticateResult.Fail(token.Error.Message);
        // Callback tokens authenticate only on the executor callback endpoint (ExecutorCallbackAuthenticationHandler).
        if (token.Value.Kind != ApiTokenKind.Standard)
            return AuthenticateResult.Fail("This token is only valid for executor callbacks.");

        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, token.Value.OwnerId.ToString()),
            new(MarshalClaims.Owner, token.Value.OwnerId.ToString()),
            new(MarshalClaims.TokenId, token.Value.Id.ToString()),
            .. token.Value.Scopes.Select(scope => new Claim(MarshalClaims.Scope, scope)),
        ];
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties) =>
        BearerChallenge.Write(Response, (await HandleAuthenticateOnceSafeAsync()).Failure?.Message);
}

/// <summary>The <c>WWW-Authenticate</c> header of a bearer 401: the reason travels as <c>error_description</c> (RFC 6750).</summary>
internal static class BearerChallenge
{
    public static void Write(HttpResponse response, string? failure)
    {
        response.StatusCode = StatusCodes.Status401Unauthorized;
        if (string.IsNullOrWhiteSpace(failure))
        {
            response.Headers.WWWAuthenticate = "Bearer";
            return;
        }

        // Quoted-string: no quotes, backslashes or non-ASCII characters.
        string description = new([.. failure.Where(character => character is >= ' ' and <= '~' and not '"' and not '\\')]);
        response.Headers.WWWAuthenticate = $"Bearer error=\"invalid_token\", error_description=\"{description}\"";
    }
}
