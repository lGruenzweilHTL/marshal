using Microsoft.AspNetCore.Http.HttpResults;

namespace Marshal.Api.Problems;

/// <summary>
/// Maps the exceptions a request body can raise while it is read (cut off by the server limit, framework limits on
/// forms and multipart bodies, broken framing) to a 413 or 400 problem. The framework's message is never echoed.
/// </summary>
internal static class RequestBodyProblems
{
    public const string TooLargeCode = "request.too_large";

    public const string MalformedCode = "request.malformed";

    /// <summary>True for the exceptions <see cref="ToProblem"/> maps.</summary>
    public static bool IsBodyFailure(Exception exception) =>
        exception is BadHttpRequestException or InvalidDataException or IOException;

    /// <summary>True when the body was refused for its size, by the server limit or a form or multipart limit.</summary>
    public static bool IsTooLarge(Exception exception) => exception switch
    {
        BadHttpRequestException bad => bad.StatusCode == StatusCodes.Status413PayloadTooLarge,
        // The framework words its limit failures "... limit N exceeded."; its framing failures never say "limit".
        InvalidDataException invalid => invalid.Message.Contains("limit", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    public static ProblemHttpResult ToProblem(Exception exception) => IsTooLarge(exception)
        ? Problem(StatusCodes.Status413PayloadTooLarge, TooLargeCode, "The request body is too large.")
        : Problem(StatusCodes.Status400BadRequest, MalformedCode, "The request body could not be read: it is cut off or not formatted as announced.");

    private static ProblemHttpResult Problem(int status, string code, string detail) => TypedResults.Problem(
        detail: detail, statusCode: status, title: code, extensions: new Dictionary<string, object?> { ["code"] = code });
}
