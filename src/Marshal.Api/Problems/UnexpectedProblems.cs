using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;

namespace Marshal.Api.Problems;

/// <summary>
/// Shapes the ProblemDetails body of an unhandled exception: a stable code, a generic message and the trace id that
/// ties the response to the logged exception. The exception's message, type and stack never reach the body.
/// </summary>
internal static class UnexpectedProblems
{
    public const string Code = "server.unexpected";

    public const string InvalidCode = "request.invalid";

    public static void Customize(ProblemDetailsContext context)
    {
        string traceId = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        context.ProblemDetails.Extensions["traceId"] = traceId;
        if (context.Exception is null)
            return;

        context.ProblemDetails.Extensions.Remove("exception");
        // A body the binder could not read (malformed JSON, cut-off stream) is the client's fault, not an unexpected error.
        if (context.Exception is BadHttpRequestException or InvalidDataException)
        {
            bool tooLarge = RequestBodyProblems.IsTooLarge(context.Exception);
            int status = tooLarge ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status400BadRequest;
            context.HttpContext.Response.StatusCode = status;
            context.ProblemDetails.Status = status;
            context.ProblemDetails.Title = tooLarge ? RequestBodyProblems.TooLargeCode : InvalidCode;
            context.ProblemDetails.Detail = tooLarge ? "The request body is too large." : "The request could not be read. Check its body and parameters.";
            context.ProblemDetails.Extensions["code"] = context.ProblemDetails.Title;
            return;
        }

        context.ProblemDetails.Title = Code;
        context.ProblemDetails.Detail = "Something went wrong on the server.";
        context.ProblemDetails.Extensions["code"] = Code;
    }

    /// <summary>
    /// Gives the empty 400, 401, 403, 405 and 415 responses a problem body with a stable code. Responses that already
    /// have a body, and every other status, are left alone.
    /// </summary>
    public static async Task WriteStatusCodeAsync(StatusCodeContext context)
    {
        HttpContext http = context.HttpContext;
        (string Code, string Detail)? problem = http.Response.StatusCode switch
        {
            StatusCodes.Status400BadRequest => (InvalidCode, "The request could not be read. Check its body and parameters."),
            StatusCodes.Status401Unauthorized => ("auth.unauthenticated", "Sign in or send a valid API token."),
            StatusCodes.Status403Forbidden => ("auth.forbidden", "You are not allowed to do this."),
            StatusCodes.Status405MethodNotAllowed => ("request.method_not_allowed", "This path does not accept that HTTP method."),
            StatusCodes.Status415UnsupportedMediaType => ("request.unsupported_media_type", "The content type of the request body is not supported."),
            _ => null,
        };
        if (problem is null || http.RequestServices.GetService<IProblemDetailsService>() is not { } service)
            return;

        await service.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = { Status = http.Response.StatusCode, Title = problem.Value.Code, Detail = problem.Value.Detail, Extensions = { ["code"] = problem.Value.Code } },
        });
    }
}
