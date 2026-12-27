using System.Security.Claims;
using System.Text.Json;
using Marshal.Abstractions;
using Marshal.Abstractions.Audit;
using Marshal.Abstractions.Mcp;
using Marshal.Abstractions.Tools;
using Marshal.Api.Auth;
using Marshal.Api.Problems;
using Marshal.Core.Mcp;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Marshal.Api.Configuration;

/// <summary>
/// <c>/config/mcp-tools</c>: MCP tools waiting for pin approval, and the decision. Deciding is the config view's only
/// write action; only a signed-in admin decides, never a token.
/// </summary>
internal static partial class McpToolApprovalEndpoints
{
    public static RouteGroupBuilder MapMcpToolApprovalEndpoints(this RouteGroupBuilder group)
    {
        RouteGroupBuilder tools = group.MapGroup("/config/mcp-tools").WithTags("Config");
        tools.MapGet("/pending", ListPendingAsync).RequireAuthorization(Policies.Admin).WithName("ListPendingMcpTools")
            .WithDescription("MCP tools that are new or changed since the last approval, with the previous and current definitions.");
        tools.MapPost("/decisions", DecideAsync).RequireAuthorization(Policies.Human, Policies.Admin).WithName("DecideMcpTool")
            .WithDescription("Approves (the current definition becomes trusted) or rejects (hidden until it changes again) a waiting MCP tool.");
        return group;
    }

    private static async Task<Results<Ok<IReadOnlyList<McpToolApproval>>, ProblemHttpResult>> ListPendingAsync(IMcpToolPins pins, ILoggerFactory loggers, CancellationToken ct)
    {
        try
        {
            return TypedResults.Ok<IReadOnlyList<McpToolApproval>>([.. (await pins.ListPendingAsync(ct)).Select(McpToolApproval.From)]);
        }
        catch (JsonException exception)
        {
            return Corrupt(loggers, exception);
        }
    }

    private static async Task<Results<Ok<McpToolApproval>, ProblemHttpResult>> DecideAsync(
        McpToolDecisionRequest request, McpToolPinner pinner, ClaimsPrincipal user, IAuditLog audit, ILoggerFactory loggers, CancellationToken ct)
    {
        Result<McpToolPin> decided = await pinner.DecideAsync(request.ServerId, request.ToolName, request.Approve, request.Fingerprint, user.Owner(), ct);
        if (decided.IsFailure)
            return decided.Error.ToProblem();

        (AuditActorKind kind, string actor) = user.Actor();
        await audit.RecordAsync(new AuditEntry(kind, actor, request.Approve ? "mcp.tool_approve" : "mcp.tool_reject", $"{request.ServerId}/{request.ToolName}",
            new { fingerprint = decided.Value.Fingerprint }), ct);
        try
        {
            return TypedResults.Ok(McpToolApproval.From(decided.Value));
        }
        catch (JsonException exception)
        {
            return Corrupt(loggers, exception);
        }
    }

    // The pin was stored by Marshal itself: JSON that no longer parses is damaged data, not a bad request.
    private static ProblemHttpResult Corrupt(ILoggerFactory loggers, JsonException exception)
    {
        LogCorrupt(loggers.CreateLogger("Marshal.Mcp"), exception);
        return TypedResults.Problem(
            detail: "A stored MCP tool definition is damaged.",
            statusCode: StatusCodes.Status500InternalServerError,
            title: "mcp.tool_definition_corrupt",
            extensions: new Dictionary<string, object?> { ["code"] = "mcp.tool_definition_corrupt" });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A stored MCP tool definition is damaged")]
    private static partial void LogCorrupt(ILogger logger, Exception exception);
}

/// <summary>A decision on a waiting MCP tool.</summary>
/// <param name="ServerId">MCP server id.</param>
/// <param name="ToolName">Tool name as the server reports it.</param>
/// <param name="Approve">True approves the current definition, false rejects it.</param>
/// <param name="Fingerprint">The reviewed definition (<c>McpToolApproval.fingerprint</c>); when another one waits by now, the decision fails with 409 <c>mcp.tool_changed</c>.</param>
public sealed record McpToolDecisionRequest(string ServerId, string ToolName, bool Approve, string? Fingerprint = null);

/// <summary>An MCP tool pin with its definitions.</summary>
/// <param name="ServerId">MCP server id.</param>
/// <param name="ToolName">Tool name as the server reports it.</param>
/// <param name="Change"><c>new</c> or <c>changed</c>.</param>
/// <param name="State"><c>approved</c>, <c>pending</c> or <c>rejected</c>.</param>
/// <param name="Previous">The last approved definition (name, title, description, inputSchema, outputSchema, annotations); null for a new tool.</param>
/// <param name="Current">The definition the server reports now. Untrusted server text: show it, never render it as HTML.</param>
/// <param name="FirstSeen">When the server first reported the current definition.</param>
/// <param name="Fingerprint">Identifies the current definition; send it back with the decision.</param>
public sealed record McpToolApproval(string ServerId, string ToolName, McpToolChange Change, ToolPinState State, JsonElement? Previous, JsonElement Current, DateTimeOffset FirstSeen, string Fingerprint)
{
    internal static McpToolApproval From(McpToolPin pin) => new(
        pin.ServerId,
        pin.ToolName,
        pin.Change,
        pin.State,
        pin.PreviousDefinitionJson is { } previous ? Parse(previous) : null,
        Parse(pin.CurrentDefinitionJson),
        pin.FirstSeen,
        pin.Fingerprint);

    // Disposes the document: the clone does not depend on it.
    private static JsonElement Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
