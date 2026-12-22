using Marshal.Abstractions;
using Marshal.Api.Problems;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.Extensions.Options;

namespace Marshal.Api.Auth;

/// <summary>
/// Requires the antiforgery header (<c>X-XSRF-TOKEN</c>) on every state-changing API request that is not
/// bearer-authenticated, and on every state-changing request under <c>/api/v1/auth</c> whatever its headers. Browsers
/// cannot attach bearer tokens cross-site, so only cookie and anonymous requests (login, setup) need it. Runs after authorization, so unauthenticated calls to protected endpoints still get 401. The SPA
/// gets a token from <c>GET /api/v1/auth/antiforgery</c>.
/// </summary>
internal sealed partial class AntiforgeryValidationMiddleware(
    RequestDelegate next,
    IAntiforgery antiforgery,
    IOptions<AntiforgeryOptions> options,
    ILogger<AntiforgeryValidationMiddleware> logger)
{
    private const string HeaderName = "X-XSRF-TOKEN";
    private const string FormFieldName = "__RequestVerificationToken";

    public async Task InvokeAsync(HttpContext context)
    {
        if (NeedsToken(context.Request))
        {
            // The session and antiforgery cookies are Secure-only; behind the TLS proxy requests arrive as https.
            if (!context.Request.IsHttps)
            {
                await AntiforgeryErrors.HttpsRequired.ToProblem().ExecuteAsync(context);
                return;
            }

            Error? failure = null;
            if (!await HasTokenAsync(context.Request, context.RequestAborted))
                failure = AntiforgeryErrors.TokenMissing;
            else if (!context.Request.Cookies.ContainsKey(options.Value.Cookie.Name ?? string.Empty))
                failure = PageIsPlainHttp(context.Request) ? AntiforgeryErrors.CookieInsecure : AntiforgeryErrors.CookieMissing;
            if (failure is not null)
            {
                LogFailed(failure.Code);
            }
            else
            {
                try
                {
                    await antiforgery.ValidateRequestAsync(context);
                }
                catch (AntiforgeryValidationException exception)
                {
                    LogInvalid(AntiforgeryErrors.Invalid.Code, exception.Message);
                    failure = AntiforgeryErrors.Invalid;
                }
            }

            if (failure is not null)
            {
                await failure.ToProblem().ExecuteAsync(context);
                return;
            }
        }

        await next(context);
    }

    /// <summary>The token travels in the header (fetch) or, for the logout form post, in a form field.</summary>
    private static async Task<bool> HasTokenAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.Headers.ContainsKey(HeaderName))
        {
            return true;
        }

        return request.HasFormContentType && (await request.ReadFormAsync(cancellationToken)).ContainsKey(FormFieldName);
    }

    /// <summary>The browser page itself is plain http (the proxy, or the dev server, claimed https): it dropped the Secure cookie.</summary>
    private static bool PageIsPlainHttp(HttpRequest request)
    {
        string source = request.Headers.Origin.ToString();
        if (source.Length == 0)
            source = request.Headers.Referer.ToString();
        return Uri.TryCreate(source, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttp;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Antiforgery check failed: {Code}")]
    private partial void LogFailed(string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "Antiforgery check failed: {Code} ({Reason})")]
    private partial void LogInvalid(string code, string reason);

    private static bool NeedsToken(HttpRequest request) =>
        !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && !HttpMethods.IsOptions(request.Method) && !HttpMethods.IsTrace(request.Method)
        && request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
        && (IsAuthEndpoint(request.Path) || !request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// <c>/api/v&lt;n&gt;/auth/...</c>: login, setup, passkeys and logout. A bearer header skips nothing here, so a
    /// made-up one cannot turn the HTTPS and antiforgery checks off.
    /// </summary>
    private static bool IsAuthEndpoint(PathString path)
    {
        string[] segments = path.Value?.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? [];
        return segments.Length >= 3
            && segments[0].Equals("api", StringComparison.OrdinalIgnoreCase)
            && segments[1].Length > 1 && segments[1][0] is 'v' or 'V' && char.IsAsciiDigit(segments[1][1])
            && segments[2].Equals("auth", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>Failures of browser sessions shared by the antiforgery token endpoint and the validation middleware.</summary>
internal static class AntiforgeryErrors
{
    public static readonly Error HttpsRequired = new(
        "auth.https_required",
        "Browser sessions require HTTPS. Marshal saw a plain http request; behind a TLS proxy, send X-Forwarded-Proto and keep http.trustForwardedHeaders on.",
        ErrorType.Validation);

    public static readonly Error TokenMissing = new("auth.antiforgery_token_missing", "The request had no X-XSRF-TOKEN header.", ErrorType.Validation);

    public static readonly Error CookieInsecure = new(
        "auth.antiforgery_cookie_insecure",
        "The page is open over http, so the browser dropped the Secure antiforgery cookie. Open Marshal over https.",
        ErrorType.Validation);

    public static readonly Error CookieMissing = new("auth.antiforgery_cookie_missing", "The browser did not send the antiforgery cookie.", ErrorType.Validation);

    public static readonly Error Invalid = new(
        "auth.antiforgery_invalid",
        "The antiforgery token does not match the session, for example after signing in or out in another tab.",
        ErrorType.Validation);
}
