using System.Security.Claims;
using Marshal.Abstractions;
using Marshal.Api.Problems;
using Marshal.Data.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;

namespace Marshal.Api.Auth;

/// <summary>
/// The <c>local</c> provider: first-run setup (claims the instance owner), password login, passkey login and passkey
/// registration for the signed-in user. Every endpoint is 404 unless a <c>local</c> provider is configured.
/// </summary>
internal static partial class LocalAuthEndpoints
{
    public static RouteGroupBuilder MapLocalAuthEndpoints(this RouteGroupBuilder group)
    {
        RouteGroupBuilder local = group.MapGroup("/auth/local").WithTags("Auth").AddEndpointFilter(RequireLocalProvider).AddEndpointFilter(LimitAttempts)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        local.MapGet("/setup", GetSetupAsync).AllowAnonymous().WithName("GetLocalSetup")
            .WithDescription("200 while the instance owner is unclaimed and the first-run setup is available, otherwise 404.");
        local.MapPost("/setup", SetupAsync).AllowAnonymous().WithName("CompleteLocalSetup")
            .WithDescription("Claims the instance owner: needs the setup code, sets user name, display name and password, grants admin and signs in.");
        local.MapPost("/login", PasswordLoginAsync).AllowAnonymous().WithName("LocalPasswordLogin")
            .WithDescription("Signs in with user name and password.");
        local.MapPost("/passkey/options", PasskeyRequestOptionsAsync).AllowAnonymous().WithName("LocalPasskeyRequestOptions").Produces(StatusCodes.Status200OK)
            .WithDescription("WebAuthn request options (PublicKeyCredentialRequestOptions JSON) for passkey login.");
        local.MapPost("/passkey", PasskeyLoginAsync).AllowAnonymous().WithName("LocalPasskeyLogin")
            .WithDescription("Signs in with a passkey assertion (PublicKeyCredential JSON).");
        local.MapPost("/passkeys/creation-options", PasskeyCreationOptionsAsync).RequireAuthorization().WithName("LocalPasskeyCreationOptions").Produces(StatusCodes.Status200OK)
            .WithDescription("WebAuthn creation options (PublicKeyCredentialCreationOptions JSON) to add a passkey to the signed-in user.");
        local.MapPost("/passkeys", RegisterPasskeyAsync).RequireAuthorization().WithName("RegisterLocalPasskey")
            .WithDescription("Stores a passkey attestation for the signed-in user.");
        return group;
    }

    private static readonly Error SetupCodeRequired = new(
        "auth.setup_code_required",
        "Claiming the admin account needs the setup code. Run 'marshal setup-code' in the container to get it.",
        ErrorType.Validation);

    private static readonly Error SetupCodeInvalid = new(
        "auth.setup_code_invalid",
        "The setup code is wrong, or it was replaced by a newer one. Run 'marshal setup-code' in the container to get a new code.",
        ErrorType.Validation);

    private static async ValueTask<object?> RequireLocalProvider(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        LocalProvider(context.HttpContext) is null
            ? new Error("auth.local_not_configured", "The local login provider is not configured.", ErrorType.NotFound).ToProblem()
            : await next(context);

    // Per client address (behind a trusted proxy, the forwarded one); every local endpoint counts, so guessing cannot move to another one.
    private static async ValueTask<object?> LimitAttempts(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        TimeSpan? retryAfter = http.RequestServices.GetRequiredService<LoginRateLimiter>().TryAcquire(http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        return retryAfter is null
            ? await next(context)
            : TooManyRequests(http, "auth.rate_limited", "Too many sign-in attempts. Try again later.", retryAfter.Value);
    }

    private static async Task<Results<Ok<LocalSetupStatus>, ProblemHttpResult>> GetSetupAsync(UserAccounts accounts, CancellationToken ct) =>
        await accounts.FindUnclaimedOwnerAsync(ct) is null ? SetupUnavailable() : TypedResults.Ok(new LocalSetupStatus(true));

    private static async Task<Results<NoContent, ProblemHttpResult>> SetupAsync(LocalSetupRequest request, UserAccounts accounts, HttpContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrEmpty(request.Password))
            return new Error("auth.setup_invalid", "userName and password are required.", ErrorType.Validation).ToProblem();

        await UserAccounts.ProvisioningLock.WaitAsync(ct);
        try
        {
            User? owner = await accounts.FindUnclaimedOwnerAsync(ct);
            if (owner is null)
                return SetupUnavailable();

            if (string.IsNullOrWhiteSpace(request.SetupCode))
                return SetupCodeRequired.ToProblem();
            if (!SetupCode.Verify(request.SetupCode, owner.SetupCodeHash))
                return SetupCodeInvalid.ToProblem();

            // Saved together with the password; put back when the password is refused.
            string? codeHash = owner.SetupCodeHash;
            owner.SetupCodeHash = null;
            owner.UserName = request.UserName.Trim();
            owner.DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? owner.UserName : request.DisplayName.Trim();
            owner.LockoutEnabled = true;
            // Validates password and user name together and saves only when both pass.
            IdentityResult result = await accounts.Users.AddPasswordAsync(owner, request.Password);
            if (!result.Succeeded)
            {
                owner.SetupCodeHash = codeHash;
                return IdentityProblem("auth.setup_invalid", result);
            }

            string[] roles = [Roles.Admin];
            await accounts.SyncRolesAsync(owner, roles);
            await SignInAsync(context, owner, roles);
            return TypedResults.NoContent();
        }
        finally
        {
            UserAccounts.ProvisioningLock.Release();
        }
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> PasswordLoginAsync(LocalLoginRequest request, UserAccounts accounts, SignInManager<User> signIn, HttpContext context)
    {
        User? user = string.IsNullOrEmpty(request.UserName) ? null : await accounts.Users.FindByNameAsync(request.UserName);
        if (user is null)
        {
            // Hash work for a name that does not exist, so the response time does not tell which names do.
            SpendPasswordHashTime(accounts.Users.PasswordHasher, request.Password);
            return InvalidCredentials();
        }

        if (string.IsNullOrEmpty(request.Password))
            return InvalidCredentials();

        Microsoft.AspNetCore.Identity.SignInResult result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
            return await LockedOutAsync(context, accounts, user);
        if (!result.Succeeded)
            return InvalidCredentials();

        await SignInAsync(context, user, await accounts.Users.GetRolesAsync(user));
        return TypedResults.NoContent();
    }

    private static async Task<ContentHttpResult> PasskeyRequestOptionsAsync(PasskeyOptionsRequest? request, UserAccounts accounts, SignInManager<User> signIn)
    {
        User? user = string.IsNullOrEmpty(request?.UserName) ? null : await accounts.Users.FindByNameAsync(request.UserName);
        return TypedResults.Content(await signIn.MakePasskeyRequestOptionsAsync(user), "application/json");
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> PasskeyLoginAsync(PasskeyCredentialRequest request, UserAccounts accounts, SignInManager<User> signIn, HttpContext context, ILoggerFactory loggers)
    {
        PasskeyAssertionResult<User> assertion;
        try
        {
            assertion = await signIn.PerformPasskeyAssertionAsync(request.CredentialJson);
        }
        catch (InvalidOperationException ex) when (CeremonyNotStarted(ex))
        {
            return new Error("auth.passkey_not_started", "Request passkey options first.", ErrorType.Validation).ToProblem();
        }
        catch (InvalidOperationException ex)
        {
            LogPasskeyFailed(loggers.CreateLogger(LogCategory), "login", ex);
            return PasskeyFailed();
        }

        if (assertion.Succeeded && await accounts.Users.IsLockedOutAsync(assertion.User))
            return await LockedOutAsync(context, accounts, assertion.User);
        if (!assertion.Succeeded || !await signIn.CanSignInAsync(assertion.User))
            return InvalidCredentials();

        IdentityResult stored = await accounts.Users.AddOrUpdatePasskeyAsync(assertion.User, assertion.Passkey);
        if (!stored.Succeeded)
            return IdentityProblem("auth.passkey_invalid", stored);

        await SignInAsync(context, assertion.User, await accounts.Users.GetRolesAsync(assertion.User));
        return TypedResults.NoContent();
    }

    private static async Task<Results<ContentHttpResult, ProblemHttpResult>> PasskeyCreationOptionsAsync(ClaimsPrincipal principal, UserAccounts accounts, SignInManager<User> signIn)
    {
        User? user = await CurrentUserAsync(principal, accounts);
        if (user is null)
            return new Error("auth.user_not_found", "The signed-in user no longer exists.", ErrorType.NotFound).ToProblem();

        string options = await signIn.MakePasskeyCreationOptionsAsync(new PasskeyUserEntity
        {
            Id = user.Id.ToString(),
            Name = user.UserName ?? user.Id.ToString(),
            DisplayName = user.DisplayName,
        });
        return TypedResults.Content(options, "application/json");
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RegisterPasskeyAsync(PasskeyRegistrationRequest request, ClaimsPrincipal principal, UserAccounts accounts, SignInManager<User> signIn, ILoggerFactory loggers)
    {
        User? user = await CurrentUserAsync(principal, accounts);
        if (user is null)
            return new Error("auth.user_not_found", "The signed-in user no longer exists.", ErrorType.NotFound).ToProblem();

        PasskeyAttestationResult attestation;
        try
        {
            attestation = await signIn.PerformPasskeyAttestationAsync(request.CredentialJson);
        }
        catch (InvalidOperationException ex) when (CeremonyNotStarted(ex))
        {
            return new Error("auth.passkey_not_started", "Request creation options first.", ErrorType.Validation).ToProblem();
        }
        catch (InvalidOperationException ex)
        {
            LogPasskeyFailed(loggers.CreateLogger(LogCategory), "registration", ex);
            return PasskeyFailed();
        }

        // The attestation state names the account; it must be the signed-in user.
        if (!attestation.Succeeded || attestation.UserEntity.Id != user.Id.ToString())
            return new Error("auth.passkey_invalid", "The passkey could not be verified.", ErrorType.Validation).ToProblem();

        attestation.Passkey.Name = string.IsNullOrWhiteSpace(request.Name) ? null : request.Name.Trim();
        IdentityResult stored = await accounts.Users.AddOrUpdatePasskeyAsync(user, attestation.Passkey);
        return stored.Succeeded ? TypedResults.NoContent() : IdentityProblem("auth.passkey_invalid", stored);
    }

    private static ILoginProvider? LocalProvider(HttpContext context) =>
        context.RequestServices.GetRequiredService<IReadOnlyList<ILoginProvider>>().FirstOrDefault(provider => provider.Type == LoginProviderOptions.LocalType);

    private static Task SignInAsync(HttpContext context, User user, IEnumerable<string> roles) =>
        context.SignInAsync(MarshalAuthSchemes.Cookie, UserAccounts.CreatePrincipal(user, roles, LocalProvider(context)!.Name));

    private static async Task<User?> CurrentUserAsync(ClaimsPrincipal principal, UserAccounts accounts) =>
        principal.FindFirstValue(MarshalClaims.Owner) is { } owner ? await accounts.Users.FindByIdAsync(owner) : null;

    private static ProblemHttpResult SetupUnavailable() =>
        new Error("auth.setup_unavailable", "The first-run setup is not available.", ErrorType.NotFound).ToProblem();

    private const string LogCategory = "Marshal.Api.Auth.LocalAuth";

    /// <summary>
    /// Identity throws <see cref="InvalidOperationException"/> both when no ceremony is underway (or another kind is)
    /// and for server misconfiguration or unreadable state; only the first is the caller's mistake.
    /// </summary>
    private static bool CeremonyNotStarted(InvalidOperationException exception) =>
        exception.Message.Contains("is underway", StringComparison.Ordinal) || exception.Message.StartsWith("Expected passkey operation", StringComparison.Ordinal);

    private static ProblemHttpResult PasskeyFailed() =>
        TypedResults.Problem(title: "auth.passkey_failed", detail: "The passkey could not be processed. The server log has the cause.", statusCode: StatusCodes.Status500InternalServerError,
            extensions: new Dictionary<string, object?> { ["code"] = "auth.passkey_failed" });

    [LoggerMessage(Level = LogLevel.Error, Message = "Passkey {Step} failed on the server")]
    private static partial void LogPasskeyFailed(ILogger logger, string step, Exception exception);

    private static ProblemHttpResult InvalidCredentials() =>
        TypedResults.Problem(title: "auth.invalid_credentials", detail: "The credentials are not valid.", statusCode: StatusCodes.Status401Unauthorized,
            extensions: new Dictionary<string, object?> { ["code"] = "auth.invalid_credentials" });

    private static string? _dummyHash;

    private static void SpendPasswordHashTime(IPasswordHasher<User> hasher, string? password)
    {
        var stranger = new User { Id = default, UserName = "", DisplayName = "", CreatedAt = DateTimeOffset.UnixEpoch };
        _dummyHash ??= hasher.HashPassword(stranger, "marshal-dummy-password");
        _ = hasher.VerifyHashedPassword(stranger, _dummyHash, password ?? "");
    }

    private static async Task<ProblemHttpResult> LockedOutAsync(HttpContext context, UserAccounts accounts, User user)
    {
        DateTimeOffset? end = await accounts.Users.GetLockoutEndDateAsync(user);
        TimeSpan wait = end is { } until ? until - DateTimeOffset.UtcNow : TimeSpan.FromMinutes(5);
        return TooManyRequests(context, "auth.locked_out", "This account is locked after too many failed attempts. Try again later.", wait);
    }

    private static ProblemHttpResult TooManyRequests(HttpContext context, string code, string detail, TimeSpan retryAfter)
    {
        context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return TypedResults.Problem(title: code, detail: detail, statusCode: StatusCodes.Status429TooManyRequests,
            extensions: new Dictionary<string, object?> { ["code"] = code });
    }

    private static ProblemHttpResult IdentityProblem(string code, IdentityResult result) =>
        new Error(code, string.Join(" ", result.Errors.Select(error => error.Description)), ErrorType.Validation).ToProblem();
}

/// <summary>Whether the first-run setup is available.</summary>
public sealed record LocalSetupStatus(bool Available);

/// <summary>First-run setup: the instance owner's login.</summary>
/// <param name="UserName">Name to sign in with.</param>
/// <param name="DisplayName">Name shown in the app; the user name when empty.</param>
/// <param name="Password">The password.</param>
/// <param name="SetupCode">The one-time code that <c>marshal setup-code</c> (or the installer) printed. Optional in the schema, but the request is refused without it (<c>auth.setup_code_required</c>) or with a wrong one (<c>auth.setup_code_invalid</c>).</param>
public sealed record LocalSetupRequest(string UserName, string? DisplayName, string Password, string? SetupCode = null);

/// <summary>Password login.</summary>
public sealed record LocalLoginRequest(string UserName, string Password);

/// <summary>Passkey login options; without a user name the options allow any discoverable passkey.</summary>
public sealed record PasskeyOptionsRequest(string? UserName);

/// <summary>A <c>PublicKeyCredential</c> serialized with <c>toJSON()</c>.</summary>
public sealed record PasskeyCredentialRequest(string CredentialJson);

/// <summary>A new passkey for the signed-in user.</summary>
public sealed record PasskeyRegistrationRequest(string CredentialJson, string? Name);
